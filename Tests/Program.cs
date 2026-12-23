// Plain checks without any packages. Uses a throwaway key under HKEY_CURRENT_USER, never the real driver key.
using System.Text;
using Microsoft.Win32;
using NVFreePower;

int passed = 0, failed = 0;
void Is<T>(string what, T expected, T actual)
{
    if (EqualityComparer<T>.Default.Equals(expected, actual)) passed++;
    else { failed++; Console.WriteLine($"FAILED {what}: expected {expected}, got {actual}"); }
}
bool Refuses(Action action) { try { action(); return false; } catch (CheckFailed) { return true; } }

// The record is byte for byte what rtx-limit.ps1 wrote and the driver accepted.
Is("140 W record", "0000000000367B050004E0220200", Convert.ToHexString(Rtx.Encode(140)));
Is("decode", 125, Rtx.Decode(Rtx.Encode(125)));
Is("decode too high", null, Rtx.Decode(Rtx.Encode(141)));
Is("decode factory", null, Rtx.Decode(Rtx.Encode(115)));
Is("decode other data", null, Rtx.Decode(new byte[14]));

// The real laptop, read only. Skipped anywhere else, such as on GitHub.
var laptop = new RealLaptop();
if (Refuses(laptop.CheckModel)) Console.WriteLine("Not a supported laptop: skipping its checks");
else
{
    Is("real limit is readable", true, Rtx.InRange(LimitStore.Real.ReadSaved()));
    Is("real firmware is accepted", false, Refuses(LimitStore.Real.CheckFirmware));
    Is("real Intel screen", false, Refuses(laptop.CheckIntelScreen));
    Is("start counter", true, laptop.BootId > 0);
}

string testPath = @"Software\NVFreePowerTests-" + Guid.NewGuid().ToString("N");
var store = new LimitStore(Registry.CurrentUser, testPath);
try
{
    byte[] rom = new byte[Rtx.Offset + 100];
    Encoding.ASCII.GetBytes("Version " + Rtx.Firmware).CopyTo(rom, 200);
    void Put(int position, int value) => BitConverter.GetBytes(value).CopyTo(rom, position);
    Put(Rtx.Offset - 8, 5000); Put(Rtx.Offset - 4, 70000); Put(Rtx.Offset, 115000); Put(Rtx.Offset + 52, 100000);
    using var gpu = Registry.CurrentUser.CreateSubKey(testPath + @"\0001");
    using var session = gpu.CreateSubKey("Session");
    Is("no RTX", true, Refuses(() => store.ReadSaved()));
    gpu.SetValue("MatchingDeviceId", @"pci\" + Rtx.Device);
    session.SetValue("vbios", rom);
    byte[]? Raw() => gpu.GetValue(Rtx.ValueName) as byte[];

    var task = new FakeTask();
    ChangeResult Run(params string[] a) => Changes.Run(a, store, task);

    Is("trial", ChangeResult.Saved, Run("--try", "140", "115"));
    Is("trial saved", 140, store.ReadSaved());
    Is("trial undo", (testPath + @"\0001", 115), task.Current!.Value);
    Is("keep", ChangeResult.Saved, Run("--save", "140"));
    Is("keep removes the undo", null, task.Current);
    Is("keep saved", 140, store.ReadSaved());

    task.FailRemove = true;
    Is("undo stuck", ChangeResult.SafetyTaskFailed, Run("--save", "125"));
    Is("undo stuck changes nothing", 140, store.ReadSaved());
    task.FailRemove = false;

    Is("factory", ChangeResult.Saved, Run("--save", "115"));
    Is("factory leaves no value", null, Raw());

    task.FailCreate = true;
    Is("no undo", ChangeResult.SafetyTaskFailed, Run("--try", "140", "115"));
    Is("no undo changes nothing", null, Raw());
    task.FailCreate = false;

    foreach (string[] bad in new string[][] { ["--save", "141"], ["--save", "114"], ["--save", "abc"], ["--save"], [], ["--try", "140", "140"], ["--try", "140", "100"], ["--try", "150", "115"] })
        Is("refuses " + string.Join(' ', bad), (ChangeResult.Refused, true, true), (Run(bad), Raw() is null, task.Current is null));

    Run("--save", "125");
    Put(Rtx.Offset - 4, 80000); session.SetValue("vbios", rom);
    Is("odd firmware record", ChangeResult.Refused, Run("--try", "140", "125"));
    Is("odd firmware can still go back", ChangeResult.Saved, Run("--save", "115"));
    Put(Rtx.Offset - 4, 70000); rom[200 + 8] = (byte)'X'; session.SetValue("vbios", rom);
    Is("other firmware version", ChangeResult.Refused, Run("--save", "125"));
    rom[200 + 8] = (byte)Rtx.Firmware[0]; session.SetValue("vbios", rom);

    byte[] foreign = [1, 2, 3];
    gpu.SetValue(Rtx.ValueName, foreign);
    Is("another program's value", ChangeResult.Refused, Run("--save", "115"));
    Is("another program's value stays", "010203", Convert.ToHexString(Raw()!));
    gpu.DeleteValue(Rtx.ValueName);
    gpu.SetValue("romOverride01", foreign);
    Is("another program's second value", ChangeResult.Refused, Run("--try", "140", "115"));
    gpu.DeleteValue("romOverride01");

    using (var second = Registry.CurrentUser.CreateSubKey(testPath + @"\0002")) second.SetValue("MatchingDeviceId", @"pci\" + Rtx.Device);
    Is("two RTX entries", ChangeResult.Refused, Run("--save", "125"));
}
finally { Registry.CurrentUser.DeleteSubKeyTree(testPath, false); }

var t = new PendingTrial(140, 115, 7);
Is("ready", Phase.Ready, Trial.Evaluate(140, 140, null, 7));
Is("restart needed", Phase.RestartNeeded, Trial.Evaluate(115, 140, null, 7));
Is("silent", Phase.DriverSilent, Trial.Evaluate(115, null, null, 7));
Is("waiting", Phase.TrialWaiting, Trial.Evaluate(140, 115, t, 7));
Is("trying, before the undo ran", Phase.Trial, Trial.Evaluate(140, 140, t, 8));
Is("trying, after the undo ran", Phase.Trial, Trial.Evaluate(115, 140, t, 8));
Is("not kept", Phase.TrialEnded, Trial.Evaluate(115, 115, t, 9));
Is("driver ignored it", Phase.DriverSilent, Trial.Evaluate(140, 115, t, 8));
Is("driver didn't load", Phase.DriverSilent, Trial.Evaluate(115, null, t, 8));
Is("higher needs a trial", true, Trial.Needed(140, 125));
Is("same needs none", false, Trial.Needed(140, 140));
Is("goes back to what runs", 115, Trial.PreviousFor(140, 115));
Is("goes back to what's saved", 115, Trial.PreviousFor(115, 125));

Is("reading", new GpuReading(140, 65, 26.67, 60, 2085), RealLaptop.Parse("140.00, 65.00, 26.67, 60, 2085\r\n"));
Is("partial reading", new GpuReading(140, null, null, 60, null), RealLaptop.Parse("140.00, [N/A], [N/A], 60, [N/A]"));
Is("no reading", null, RealLaptop.Parse("No devices were found"));

// Windows' own check of the task definition. Flag 1 only validates; nothing is registered.
dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
service.Connect();
foreach (int previous in new[] { 115, 125 })
{
    string xml = RevertTask.BuildXml(Rtx.ClassPath + @"\0001", previous), error = "";
    if (previous == 125) Console.WriteLine(xml);
    try { service.GetFolder("\\").RegisterTask("NVFreePower validation", xml, 1, null, null, 5, null); }
    catch (Exception ex) { error = ex.Message; }
    Is("Windows accepts the undo task", "", error);
}

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

sealed class FakeTask : IRevertTask
{
    public (string Key, int Watts)? Current;
    public bool FailCreate, FailRemove;
    public void Create(string key, int watts) { if (FailCreate) throw new IOException(); Current = (key, watts); }
    public void Remove() { if (FailRemove) throw new IOException(); Current = null; }
}
