using System.Windows;

namespace NVFreePower;

public partial class App : Application
{
    private void StartApp(object sender, StartupEventArgs e)
    {
        if (e.Args is ["--save" or "--try", ..])
        {
            Shutdown((int)Changes.Run(e.Args, LimitStore.Real, new RevertTask()));
            return;
        }
#if DEBUG
        if (e.Args is ["--preview", var state, ..])
        {
            Preview.Show(state, e.Args.ElementAtOrDefault(2));
            return;
        }
#endif
        new MainWindow(new RealLaptop()).Show();
    }
}
