using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NVFreePower;

public partial class MainWindow : Window
{
    private readonly ILaptop _laptop;
    private readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private Func<Task>? _confirmed;
    private int? _active;
    private int _saved = Rtx.Factory;
    private bool _checksPassed, _canChange, _busy, _reading;
    private string? _notice;
    private int _hottest;

    public MainWindow(ILaptop laptop)
    {
        InitializeComponent();
        _laptop = laptop;
        MaxHeight = SystemParameters.WorkArea.Height;
        _live.Tick += async (_, _) => await ReadLiveAsync();
        Loaded += async (_, _) => await RefreshAsync(moveSlider: true);
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) StopLive(); };
        Closed += (_, _) => StopLive();
    }

    private int Chosen => (int)WattSlider.Value;

    internal async Task RefreshAsync(bool moveSlider = false)
    {
        RunChecks();
        _active = (await _laptop.ReadGpuAsync())?.MaximumWatts;
        var trial = _laptop.Trial;
        Phase phase;
        try { phase = Trial.Evaluate(_saved, _active, trial, _laptop.BootId); }
        catch (CheckFailed ex) { phase = Phase.DriverSilent; _checksPassed = _canChange = false; _notice = ex.Message; }
        if (phase == Phase.TrialEnded)
        {
            _laptop.Trial = null;
            _notice = $"The {trial!.Target} W trial wasn't kept, so the previous limit is back.";
            phase = Trial.Evaluate(_saved, _active, null, _laptop.BootId);
        }
        ShowPhase(phase, trial);
        if (moveSlider) WattSlider.Value = Math.Clamp(trial?.Target ?? _saved, Rtx.Factory, Rtx.Highest);
        ShowChoice();
    }

    private void RunChecks()
    {
        CheckList.Children.Clear();
        _checksPassed = true;
        _checksPassed &= AddCheck($"Predator {Rtx.Model}", _laptop.CheckModel);
        _canChange = AddCheck("No other program has changed the limit", () => _saved = _laptop.ReadSaved());
        _checksPassed &= _canChange;
        _checksPassed &= AddCheck($"RTX 5070 Ti with firmware {Rtx.Firmware}", _laptop.CheckFirmware);
        _checksPassed &= AddCheck("Intel graphics are available as a backup", _laptop.CheckIntelScreen);
        _checksPassed &= AddCheck("Charger plugged in", () => { if (!_laptop.PluggedIn) throw new CheckFailed("Plug in the charger before raising the limit."); });
    }

    private bool AddCheck(string name, Action check)
    {
        string? problem = null;
        try { check(); }
        catch (CheckFailed ex) { problem = ex.Message; }
        catch (Exception ex) { problem = "Couldn't check this: " + ex.Message; }
        var mark = new TextBlock { Text = problem is null ? "\uE73E" : "\uE711", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), Width = 24, Margin = new(0, 3, 0, 0) };
        mark.SetResourceReference(ForegroundProperty, problem is null ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush");
        var row = new DockPanel { Margin = new(0, 2, 0, 2) };
        row.Children.Add(mark);
        row.Children.Add(new TextBlock { Text = problem ?? name, TextWrapping = TextWrapping.Wrap });
        CheckList.Children.Add(row);
        return problem is null;
    }

    private void ShowPhase(Phase phase, PendingTrial? trial)
    {
        ActiveText.Text = _active is { } watts ? $"{watts} W" : "Unknown";
        SavedText.Text = !_canChange ? "Unknown" : $"{(phase == Phase.Trial ? trial!.Previous : _saved)} W";
        (StatusTitle.Text, StatusText.Text) = phase switch
        {
            Phase.TrialWaiting => ($"{trial!.Target} W is ready to try",
                $"Restart Windows to start the trial. It lasts for one restart: unless you keep it, {trial.Previous} W comes back the next time you restart."),
            Phase.Trial => ($"Trying {trial!.Target} W",
                $"Play a game or run a benchmark for a while, then decide. If it crashes or the screen stays black, restart: {trial.Previous} W comes back by itself."),
            Phase.RestartNeeded => ("Restart to finish", $"{_saved} W is saved and starts with the next restart. Use Restart, not Shut down."),
            Phase.DriverSilent => (trial is null ? "The RTX driver isn't answering" : "The trial didn't start properly",
                trial is null ? "The limit can't be raised right now. You can still go back to factory." : $"Go back to {trial.Previous} W, then restart Windows."),
            _ => (_active == Rtx.Factory ? "Running at the factory limit" : $"Running at {_active} W", "Nothing is waiting.")
        };
        if (_notice is not null) StatusText.Text = _notice + (phase == Phase.Ready ? "" : " " + StatusText.Text);
        _notice = null;

        bool inTrial = trial is not null && phase is Phase.Trial or Phase.TrialWaiting || phase == Phase.DriverSilent && trial is not null;
        Show(KeepButton, phase == Phase.Trial);
        KeepButton.Content = $"Keep {trial?.Target} W";
        Show(RestartButton, phase is Phase.TrialWaiting or Phase.RestartNeeded);
        Show(BackButton, inTrial);
        BackButton.Content = phase == Phase.TrialWaiting ? "Cancel the trial" : $"Go back to {trial?.Previous} W";
        Show(StatusButtons, inTrial || phase == Phase.RestartNeeded);
        Show(ChooseCard, !inTrial);
    }

    private static void Show(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void ShowChoice()
    {
        if (ApplyButton is null) return;
        WattText.Text = $"{Chosen} W";
        bool raise = _active is not { } active || Trial.Needed(Chosen, active);
        bool allowed = Chosen == Rtx.Factory ? _canChange : raise ? _checksPassed && _active is not null : _canChange && _checksPassed;
        ApplyButton.IsEnabled = !_busy && allowed && Chosen != _saved;
        ChoiceText.Text = Chosen == _saved ? "This limit is already saved."
            : !allowed ? "Not available until every safety check passes."
            : raise ? "Higher than now, so it starts as a one-restart trial. Expect more heat and fan noise."
            : "Not higher than now, so it's saved right away and starts with the next restart.";
    }

    private void OnSlide(object sender, RoutedPropertyChangedEventArgs<double> e) => ShowChoice();
    private void OnPreset(object sender, RoutedEventArgs e) => WattSlider.Value = int.Parse((string)((Button)sender).Tag);

    private void OnApply(object sender, RoutedEventArgs e)
    {
        int target = Chosen;
        if (_active is { } active && Trial.Needed(target, active))
        {
            int previous = Trial.PreviousFor(_saved, active);
            Ask($"Try {target} W?",
                $"•  Windows asks for administrator permission.\n•  The new limit starts after a restart.\n" +
                $"•  It lasts for one restart. Click Keep if all is well, otherwise {previous} W comes back by itself.\n" +
                $"•  If the screen ever stays black, hold the power button and start again.\n\n" +
                $"The firmware is never changed, but Acer didn't sell this laptop with {target} W, so it's at your own risk.",
                $"Try {target} W", async () =>
                {
                    int boot = _laptop.BootId;
                    if (!await ChangeAsync("--try", $"{target}", $"{previous}")) return;
                    _laptop.Trial = new(target, previous, boot);
                    _laptop.OpenAfterSignIn(true);
                });
        }
        else
            Ask(target == Rtx.Factory ? "Go back to the factory limit?" : $"Save {target} W?",
                "Windows asks for administrator permission. The limit starts after a restart.", $"Save {target} W",
                () => ChangeAsync("--save", $"{target}"));
    }

    private async void OnKeep(object sender, RoutedEventArgs e)
    {
        if (_laptop.Trial is not { } trial) return;
        await RunAsync(async () => { if (await ChangeAsync("--save", $"{trial.Target}")) EndTrial(); });
    }

    private async void OnBack(object sender, RoutedEventArgs e)
    {
        if (_laptop.Trial is not { } trial) return;
        await RunAsync(async () => { if (await ChangeAsync("--save", $"{trial.Previous}")) EndTrial(); });
    }

    private void EndTrial()
    {
        _laptop.Trial = null;
        _laptop.OpenAfterSignIn(false);
    }

    private void OnRestart(object sender, RoutedEventArgs e) => Ask("Restart Windows now?", "Save your work first.", "Restart",
        () => { _laptop.Restart(); return Task.CompletedTask; });

    /// <summary>Runs one change as administrator. False, with a message for the window, when nothing was saved.</summary>
    private async Task<bool> ChangeAsync(params string[] args)
    {
        var result = await _laptop.ChangeAsync(args);
        _notice = result switch
        {
            ChangeResult.Saved => null,
            ChangeResult.Declined => "Nothing was changed: administrator permission wasn't given.",
            ChangeResult.Refused => "Nothing was changed: a safety check failed.",
            ChangeResult.SafetyTaskFailed => "Nothing was changed: Windows didn't accept the step that undoes a trial.",
            _ => "The limit couldn't be saved. The previous one was put back."
        };
        return result == ChangeResult.Saved;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        Page.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { _notice = "Something went wrong: " + ex.Message; }
        finally
        {
            _busy = false;
            Page.IsEnabled = true;
        }
        await RefreshAsync(moveSlider: true);
    }

    internal void Ask(string title, string text, string yes, Func<Task> confirmed)
    {
        (ConfirmTitle.Text, ConfirmText.Text, ConfirmYes.Content, _confirmed) = (title, text, yes, confirmed);
        Page.IsEnabled = false;
        Show(ConfirmLayer, true);
        ConfirmNo.Focus();
    }

    private void OnConfirmNo(object sender, RoutedEventArgs e) => CloseConfirm();

    private async void OnConfirmYes(object sender, RoutedEventArgs e)
    {
        var action = _confirmed;
        CloseConfirm();
        if (action is not null) await RunAsync(action);
    }

    private void CloseConfirm()
    {
        _confirmed = null;
        Page.IsEnabled = true;
        Show(ConfirmLayer, false);
    }

    private async void OnLive(object sender, RoutedEventArgs e)
    {
        if (_live.IsEnabled) { StopLive(); return; }
        _hottest = 0;
        LiveButton.Content = "Stop";
        Show(LiveGrid, true);
        _live.Start();
        await ReadLiveAsync();
    }

    private void StopLive()
    {
        _live.Stop();
        LiveButton.Content = "Start";
    }

    private async Task ReadLiveAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var gpu = await _laptop.ReadGpuAsync();
            _hottest = Math.Max(_hottest, gpu?.Temperature ?? 0);
            LivePower.Text = gpu?.DrawWatts is { } draw ? $"{draw:0} W" : "–";
            LiveCap.Text = gpu?.LimitWatts is { } cap ? $"{cap:0} W" : "–";
            LiveTemp.Text = gpu?.Temperature is { } temperature ? $"{temperature} °C" : "–";
            LiveClock.Text = gpu?.ClockMhz is { } clock ? $"{clock} MHz" : "–";
            LiveNote.Text = _hottest > 0 ? $"Hottest so far: {_hottest} °C. PreySense's mode can set a lower cap." : "The RTX driver isn't answering.";
        }
        finally { _reading = false; }
    }
}
