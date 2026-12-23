#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NVFreePower;

/// <summary>Shows the window with made-up values, for checking its looks. Changes nothing on the laptop.</summary>
internal sealed class Preview : ILaptop
{
    private int _saved = 140, _active = 140;
    private bool _silent, _blocked;
    public int BootId => 2;
    public bool PluggedIn => !_blocked;
    public PendingTrial? Trial { get; set; }
    public void CheckModel() { }
    public void CheckFirmware() { if (_blocked) throw new CheckFailed($"The RTX firmware isn't version {Rtx.Firmware}."); }
    public void CheckIntelScreen() { }
    public int ReadSaved() => _saved;
    public Task<GpuReading?> ReadGpuAsync() => Task.FromResult(_silent ? null : new GpuReading(_active, _active, 96, 74, 2137));
    public Task<ChangeResult> ChangeAsync(params string[] args) { _saved = int.Parse(args[1]); return Task.FromResult(ChangeResult.Saved); }
    public void OpenAfterSignIn(bool open) { }
    public void Restart() { }

    public static async void Show(string state, string? picture)
    {
        var fake = new Preview();
        switch (state)
        {
            case "factory" or "confirm": fake._saved = fake._active = 115; break;
            case "waiting": fake._active = 115; fake.Trial = new(140, 115, 2); break;
            case "trial": fake._saved = 115; fake.Trial = new(140, 115, 1); break;
            case "ended": fake._saved = fake._active = 115; fake.Trial = new(140, 115, 1); break;
            case "restart": fake._saved = 125; break;
            case "silent": fake._silent = true; break;
            case "blocked": fake._saved = fake._active = 115; fake._blocked = true; break;
        }
        var window = new MainWindow(fake);
        if (picture is not null) (window.WindowStartupLocation, window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated) = (WindowStartupLocation.Manual, -6000, 0, false, false);
        window.Show();
        await Task.Delay(600);
        if (state is "confirm" or "factory" or "blocked") window.WattSlider.Value = 140;
        if (state == "confirm") window.ApplyButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if (state == "trial") window.LiveButton.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if (picture is null) return;
        await Task.Delay(500);
        var root = (FrameworkElement)window.Content;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            draw.DrawRectangle((Brush)window.FindResource("SolidBackgroundFillColorBaseBrush"), null, area);
            draw.DrawRectangle(new VisualBrush(root), null, area);
        }
        var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(picture)) png.Save(file);
        Application.Current.Shutdown();
    }
}
#endif
