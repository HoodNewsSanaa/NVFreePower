using System.IO;
using System.Text;
using Microsoft.Win32;

namespace NVFreePower;

/// <summary>What this tool is made for. The position is only right for this one firmware version.</summary>
public static class Rtx
{
    public const int Factory = 115, Highest = 140;
    public const string Model = "PHN16S-71";
    public const string Device = "ven_10de&dev_2f58&subsys_18711025";
    public const string Firmware = "98.05.42.00.29";
    public const int Offset = 0x57B36; // the "maximum" field of the board power record
    public const string ValueName = "romOverride00";
    public const string ClassPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static bool InRange(int watts) => watts is >= Factory and <= Highest;

    /// <summary>NVIDIA's override record: 5 zero bytes (any image), offset, length 4, the value in milliwatts.</summary>
    public static byte[] Encode(int watts) =>
        [0, 0, 0, 0, 0, .. BitConverter.GetBytes(Offset), 4, .. BitConverter.GetBytes(watts * 1000)];

    /// <summary>Watts if the bytes are exactly what this tool writes, otherwise null.</summary>
    public static int? Decode(byte[]? bytes)
    {
        if (bytes is not { Length: 14 }) return null;
        int watts = BitConverter.ToInt32(bytes, 10) / 1000;
        return watts > Factory && watts <= Highest && Encode(watts).AsSpan().SequenceEqual(bytes) ? watts : null;
    }
}

public sealed class CheckFailed(string message) : Exception(message);

/// <summary>Reads and writes the saved limit. The root is a parameter so that tests never touch the real one.</summary>
public sealed class LimitStore(RegistryKey hive, string classPath)
{
    public static LimitStore Real { get; } = new(Registry.LocalMachine, Rtx.ClassPath);

    public string FindKey()
    {
        using var root = hive.OpenSubKey(classPath) ?? throw new CheckFailed("Windows' list of graphics drivers wasn't found.");
        var found = root.GetSubKeyNames().Where(name => name.Length == 4 && name.All(char.IsAsciiDigit)).Where(name =>
        {
            using var key = root.OpenSubKey(name);
            return key?.GetValue("MatchingDeviceId") is string id && id.Contains(Rtx.Device, StringComparison.OrdinalIgnoreCase);
        }).ToList();
        return found.Count == 1 ? classPath + "\\" + found[0]
            : throw new CheckFailed($"Expected one RTX 5070 Ti Laptop driver, found {found.Count}.");
    }

    /// <summary>The saved limit in watts (factory when nothing is saved). Throws for a value another program wrote.</summary>
    public int ReadSaved()
    {
        using var key = hive.OpenSubKey(FindKey())!;
        if (key.GetValueNames().Any(name => name.StartsWith("romOverride", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals(Rtx.ValueName, StringComparison.OrdinalIgnoreCase)))
            throw new CheckFailed("Another program has saved a firmware override.");
        object? value = key.GetValue(Rtx.ValueName);
        if (value is null) return Rtx.Factory;
        return Rtx.Decode(value as byte[]) ?? throw new CheckFailed("Another program has saved a firmware override.");
    }

    /// <summary>The driver's own copy of the firmware must be the known version, with the expected record around the maximum.</summary>
    public void CheckFirmware()
    {
        using var key = hive.OpenSubKey(FindKey() + @"\Session");
        if (key?.GetValue("vbios") is not byte[] rom || rom.Length < Rtx.Offset + 60)
            throw new CheckFailed("The driver's copy of the RTX firmware wasn't found.");
        if (rom.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Rtx.Firmware)) < 0)
            throw new CheckFailed($"The RTX firmware isn't version {Rtx.Firmware}.");
        int At(int position) => BitConverter.ToInt32(rom, position);
        if (At(Rtx.Offset - 8) != 5000 || At(Rtx.Offset - 4) != 70000 || At(Rtx.Offset + 52) != 100000 ||
            At(Rtx.Offset) is < Rtx.Factory * 1000 or > Rtx.Highest * 1000)
            throw new CheckFailed("The power record in the firmware doesn't look as expected.");
    }

    /// <summary>Saves a limit (factory removes the override), reads it back, and restores the old value if that fails.</summary>
    public void Write(int watts)
    {
        if (!Rtx.InRange(watts)) throw new CheckFailed($"The limit must be {Rtx.Factory} to {Rtx.Highest} W.");
        int old = ReadSaved(); // also refuses to touch another program's override
        if (watts != Rtx.Factory) CheckFirmware();
        using var key = hive.OpenSubKey(FindKey(), writable: true)!;
        try
        {
            Set(key, watts);
            key.Flush();
            if (ReadSaved() != watts) throw new IOException("The saved limit did not read back correctly.");
        }
        catch
        {
            Set(key, old);
            throw;
        }
    }

    private static void Set(RegistryKey key, int watts)
    {
        if (watts == Rtx.Factory) key.DeleteValue(Rtx.ValueName, throwOnMissingValue: false);
        else key.SetValue(Rtx.ValueName, Rtx.Encode(watts), RegistryValueKind.Binary);
    }
}
