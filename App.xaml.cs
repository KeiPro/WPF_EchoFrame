using System.IO;
using System.Windows;
using EchoFrame.Verification;
using EchoFrame.Views;

namespace EchoFrame;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = e.Args is ["--verify", var verifyPath]
            ? new MainWindow(Path.Combine(Path.GetFullPath(verifyPath), "bookmarks.json"))
            : new MainWindow();
        MainWindow = window;
        if (e.Args is ["--verify", var path])
        {
            window.ContentRendered += async (_, _) =>
            {
                try
                {
                    Shutdown(await ViewerVerification.RunAsync(window, Path.GetFullPath(path)));
                }
                catch (Exception exception)
                {
                    Directory.CreateDirectory(path);
                    File.WriteAllText(Path.Combine(path, "verification-error.txt"), exception.ToString());
                    Shutdown(1);
                }
            };
        }
        window.Show();
    }
}
