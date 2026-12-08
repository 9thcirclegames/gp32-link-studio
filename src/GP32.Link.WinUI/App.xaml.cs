using Microsoft.UI.Xaml;

namespace GP32.Link.WinUI;

public partial class App : Application
{
    public static Window? MainWindowRef { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var win = new Views.MainWindow();
            MainWindowRef = win;
            win.AppWindow.SetIcon(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
            win.Activate();
            win.AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 650));
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(System.AppContext.BaseDirectory, "crash.log"),
                ex.ToString());
            throw;
        }
    }
}
