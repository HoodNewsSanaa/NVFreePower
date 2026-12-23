namespace NVFreePower;

public enum ChangeResult { Saved = 0, Refused = 10, SafetyTaskFailed = 11, SaveFailed = 12, Declined = 13 }

/// <summary>The part that runs as administrator: one change, then it exits. Everything is checked again here.</summary>
public static class Changes
{
    public static ChangeResult Run(string[] args, LimitStore store, IRevertTask task)
    {
        try
        {
            return args switch
            {
                ["--save", var watts] when int.TryParse(watts, out int w) => Save(w, store, task),
                ["--try", var watts, var previous] when int.TryParse(watts, out int w) && int.TryParse(previous, out int p) =>
                    Try(w, p, store, task),
                _ => ChangeResult.Refused
            };
        }
        catch (CheckFailed) { return ChangeResult.Refused; }
        catch { return ChangeResult.SaveFailed; }
    }

    /// <summary>Saves a limit for good. The safety task goes first, or it would undo this at the next start.</summary>
    private static ChangeResult Save(int watts, LimitStore store, IRevertTask task)
    {
        Check(watts, store);
        try { task.Remove(); } catch { return ChangeResult.SafetyTaskFailed; }
        store.Write(watts);
        return ChangeResult.Saved;
    }

    /// <summary>Saves a limit for one restart. Without a working safety task, nothing is changed.</summary>
    private static ChangeResult Try(int watts, int previous, LimitStore store, IRevertTask task)
    {
        Check(watts, store);
        if (!Rtx.InRange(previous) || previous >= watts) return ChangeResult.Refused;
        try { task.Create(store.FindKey(), previous); }
        catch
        {
            try { task.Remove(); } catch { }
            return ChangeResult.SafetyTaskFailed;
        }
        try { store.Write(watts); }
        catch
        {
            try { task.Remove(); } catch { }
            throw;
        }
        return ChangeResult.Saved;
    }

    private static void Check(int watts, LimitStore store)
    {
        if (!Rtx.InRange(watts)) throw new CheckFailed("Out of range.");
        store.ReadSaved();
        if (watts != Rtx.Factory) store.CheckFirmware();
    }
}
