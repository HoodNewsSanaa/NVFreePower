using System.IO;
using System.Text.Json;
using System.Xml.Linq;

namespace NVFreePower;

/// <summary>A higher limit that was saved for one restart only.</summary>
public sealed record PendingTrial(int Target, int Previous, int BootId);

public enum Phase { Ready, RestartNeeded, TrialWaiting, Trial, TrialEnded, DriverSilent }

public static class Trial
{
    /// <summary>Only a limit above the one running now is new to this laptop and needs a trial.</summary>
    public static bool Needed(int target, int active) => target > active;

    /// <summary>What comes back if the trial isn't kept: never more than what runs now.</summary>
    public static int PreviousFor(int saved, int active) => Math.Min(saved, active);

    public static Phase Evaluate(int saved, int? active, PendingTrial? trial, int bootId)
    {
        if (trial is null)
            return active is null ? Phase.DriverSilent : active == saved ? Phase.Ready : Phase.RestartNeeded;
        if (active == trial.Target) return Phase.Trial;
        if (bootId == trial.BootId) return Phase.TrialWaiting;
        // Still saved but not running after a restart: the driver ignored it or didn't load, so offer the way back.
        return active is null || saved == trial.Target ? Phase.DriverSilent : Phase.TrialEnded;
    }
}

/// <summary>Remembers the trial between restarts, in a file next to the app.</summary>
public sealed class TrialFile(string path)
{
    public PendingTrial? Load()
    {
        try
        {
            var trial = JsonSerializer.Deserialize<PendingTrial>(File.ReadAllText(path));
            return trial is not null && Rtx.InRange(trial.Target) && Rtx.InRange(trial.Previous) ? trial : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(PendingTrial trial)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(trial));
    }

    public void Clear() { try { File.Delete(path); } catch (IOException) { } }
}

public interface IRevertTask
{
    void Create(string keyPath, int previousWatts);
    void Remove();
}

/// <summary>
/// A one-time Windows task that puts the previous limit back a minute after the next start, while the new one is
/// already running. After a crash or a black screen, the next start is therefore back on the previous limit. It only runs
/// Windows' own reg.exe and schtasks.exe, never a file that another program could replace.
/// </summary>
public sealed class RevertTask : IRevertTask
{
    public const string Name = "NVFreePower - undo trial";
    private const int CreateOrUpdate = 6, ServiceAccount = 5, NotFound = unchecked((int)0x80070002);

    public static string BuildXml(string keyPath, int previousWatts)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string key = "\"HKLM\\" + keyPath + "\"";
        string undo = previousWatts == Rtx.Factory
            ? $"delete {key} /v {Rtx.ValueName} /f"
            : $"add {key} /v {Rtx.ValueName} /t REG_BINARY /d {Convert.ToHexString(Rtx.Encode(previousWatts))} /f";
        XElement Run(string exe, string arguments) => new(ns + "Exec",
            new XElement(ns + "Command", Path.Combine(Environment.SystemDirectory, exe)), new XElement(ns + "Arguments", arguments));
        return new XElement(ns + "Task", new XAttribute("version", "1.2"),
            new XElement(ns + "RegistrationInfo", new XElement(ns + "Description",
                $"Puts the RTX power limit back to {previousWatts} W unless the trial is kept in NVFreePower.")),
            new XElement(ns + "Triggers", new XElement(ns + "BootTrigger", new XElement(ns + "Delay", "PT1M"))),
            new XElement(ns + "Principals", new XElement(ns + "Principal", new XAttribute("id", "System"),
                new XElement(ns + "UserId", "S-1-5-18"), new XElement(ns + "RunLevel", "HighestAvailable"))),
            new XElement(ns + "Settings",
                new XElement(ns + "DisallowStartIfOnBatteries", false),
                new XElement(ns + "StopIfGoingOnBatteries", false),
                new XElement(ns + "ExecutionTimeLimit", "PT5M")),
            new XElement(ns + "Actions", new XAttribute("Context", "System"),
                Run("reg.exe", undo), Run("schtasks.exe", $"/delete /tn \"{Name}\" /f"))).ToString();
    }

    private static dynamic Folder()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    public void Create(string keyPath, int previousWatts)
    {
        dynamic folder = Folder();
        folder.RegisterTask(Name, BuildXml(keyPath, previousWatts), CreateOrUpdate, null, null, ServiceAccount, null);
        if (!(bool)folder.GetTask(Name).Enabled) throw new IOException("The safety task is disabled.");
    }

    public void Remove()
    {
        dynamic folder = Folder();
        try { folder.DeleteTask(Name, 0); } catch (Exception ex) when (ex.HResult == NotFound) { }
        try { _ = folder.GetTask(Name); } catch (Exception ex) when (ex.HResult == NotFound) { return; }
        throw new IOException("The safety task could not be removed.");
    }
}
