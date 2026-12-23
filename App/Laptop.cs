using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NVFreePower;

public sealed record GpuReading(int MaximumWatts, double? LimitWatts, double? DrawWatts, int? Temperature, int? ClockMhz);

/// <summary>What the window needs to know about the laptop, and the few things it can start.</summary>
public interface ILaptop
{
    int BootId { get; }
    bool PluggedIn { get; }
    void CheckModel();
    void CheckIntelScreen();
    void CheckFirmware();
    int ReadSaved();
    Task<GpuReading?> ReadGpuAsync();
    PendingTrial? Trial { get; set; }
    Task<ChangeResult> ChangeAsync(params string[] args);
    void OpenAfterSignIn(bool open);
    void Restart();
}

public sealed class RealLaptop : ILaptop
{
    private readonly TrialFile _trial = new(Path.Combine(AppContext.BaseDirectory, "data", "trial.json"));

    public int BootId => Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "BootId", null) as int?
        ?? throw new CheckFailed("Windows' start counter wasn't found.");

    public bool PluggedIn => GetSystemPowerStatus(out var status) && status.Ac == 1;

    public void CheckModel()
    {
        string? model = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", null) as string;
        if (model?.Contains(Rtx.Model, StringComparison.OrdinalIgnoreCase) != true)
            throw new CheckFailed($"This tool only supports the Predator {Rtx.Model}.");
    }

    /// <summary>With Intel graphics on, the laptop starts on them, so there is a picture even if the RTX driver fails.</summary>
    public void CheckIntelScreen()
    {
        for (uint i = 0; ; i++)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevicesW(null, i, ref device, 0))
                throw new CheckFailed("Intel graphics are off (dGPU Only in the BIOS). Choose Auto in PreySense first, so there's a picture if the RTX fails.");
            if (device.Adapter.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return;
        }
    }

    public void CheckFirmware() => LimitStore.Real.CheckFirmware();
    public int ReadSaved() => LimitStore.Real.ReadSaved();

    public PendingTrial? Trial
    {
        get => _trial.Load();
        set { if (value is null) _trial.Clear(); else _trial.Save(value); }
    }

    /// <summary>Asks NVIDIA's own tool. This wakes the RTX, so it only runs when the window needs it.</summary>
    public async Task<GpuReading?> ReadGpuAsync()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                "--query-gpu=power.max_limit,enforced.power.limit,power.draw,temperature.gpu,clocks.gr --format=csv,noheader,nounits")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                string text = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                return process.ExitCode == 0 ? Parse(text) : null;
            }
            catch (OperationCanceledException) { process.Kill(); return null; }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return null; }
    }

    public static GpuReading? Parse(string text)
    {
        var values = text.Trim().Split('\n')[0].Split(',').Select(part =>
            double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : (double?)null).ToArray();
        return values.Length == 5 && values[0] is { } maximum
            ? new((int)Math.Round(maximum), values[1], values[2], (int?)values[3], (int?)values[4]) : null;
    }

    public async Task<ChangeResult> ChangeAsync(params string[] args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, string.Join(' ', args))
            { UseShellExecute = true, Verb = "runas" })!;
            await process.WaitForExitAsync();
            return Enum.IsDefined((ChangeResult)process.ExitCode) ? (ChangeResult)process.ExitCode : ChangeResult.SaveFailed;
        }
        catch (System.ComponentModel.Win32Exception) { return ChangeResult.Declined; }
    }

    public void OpenAfterSignIn(bool open)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce");
        if (open) key.SetValue("NVFreePower", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("NVFreePower", throwOnMissingValue: false);
    }

    // Without /f, so an app with unsaved work can still stop the restart.
    public void Restart() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0")
    { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte Ac, Battery, Percent, Saver; public int Life, FullLife; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Adapter;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);
}
