using Microsoft.UI.Xaml;
using GP32.Link.Core;

namespace GP32.Link.WinUI;

public partial class App : Application
{
    public static Window? MainWindowRef { get; private set; }

    public App()
    {
        InitializeComponent();
        Resources[nameof(Services.TransferDialogs.MonoFontFamily)] =
            new Microsoft.UI.Xaml.Media.FontFamily(Services.TransferDialogs.MonoFontFamily);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var win = new Views.MainWindow();
            MainWindowRef = win;
            win.AppWindow.SetIcon(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
            win.Activate();
            win.ApplyStartupPlacement();
        }
        catch (Exception ex)
        {
            try
            {
                var crashLog = AppPaths.Default.CrashLog;
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(crashLog)!);
                System.IO.File.WriteAllText(crashLog, ex.ToString());
            }
            catch
            {
                try
                {
                    System.IO.File.WriteAllText(
                        System.IO.Path.Combine(System.AppContext.BaseDirectory, "crash.log"),
                        ex.ToString());
                }
                catch
                {
                }
            }
            throw;
        }
    }
}
