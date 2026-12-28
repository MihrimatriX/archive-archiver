using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace ArchiveArchiver;

public partial class App : Application
{
    private static Mutex? instanceLock;
    private bool ownsCache;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The tests open and close windows of their own; closing the last one must not end the run early.
        if (e.Args.FirstOrDefault() is "--screenshot" or "--selftest") ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (e.Args.FirstOrDefault() == "--screenshot")
        {
            AttachConsole(-1);
            try
            {
                await SelfTest.Screenshots(e.Args.ElementAtOrDefault(1) ?? "screenshots");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("screenshot FAILED: " + ex);
                Shutdown(1);
            }
            return;
        }
        if (e.Args.FirstOrDefault() == "--selftest")
        {
            AttachConsole(-1);   // WinExe has no console of its own; borrow the parent's
            try
            {
                await SelfTest.Run(e.Args.ElementAtOrDefault(1));
                Console.WriteLine("selftest ok");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("selftest FAILED: " + ex.Message);
                Shutdown(1);
            }
            return;
        }
        // One window only: two windows would share settings.json and could move the same files.
        instanceLock = new Mutex(true, "ArchiveArchiver.SingleInstance", out var first);
        if (!first)
        {
            System.Windows.MessageBox.Show("Arşivci zaten açık.", "Arşivci");
            Shutdown();
            return;
        }
        CatchErrors();
        MetadataService.ClearCache();
        ownsCache = true;
        var sandbox = e.Args.FirstOrDefault() == "--deneme";
        if (sandbox) SelfTest.Sandbox();
        var w = new MainWindow();
        if (sandbox) w.AppTitleBar.Title += "  ·  DENEME (gerçek dosyalara dokunmaz)";
        w.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        if (ownsCache) MetadataService.ClearCache();   // not when a second window was turned away: the first one is using it
    }

    /// An error nobody caught used to close the window without a word. Now it is written to hata.txt and the user decides
    /// whether to go on. Not in the tests: a message box would hang the build machine.
    private void CatchErrors()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Report(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write(e.ExceptionObject as Exception);   // the process is ending
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write(e.Exception);
            e.SetObserved();
        };
    }

    private bool reporting;

    private void Report(Exception ex)
    {
        ErrorLog.Write(ex);
        if (reporting) return;   // one question at a time; the rest are in the file
        reporting = true;
        var open = MainWindow is { IsVisible: true };
        var answer = System.Windows.MessageBox.Show(
            $"Beklenmeyen bir hata oldu:\n{ex.Message}\n\nAyrıntılar şu dosyada:\n{ErrorLog.FilePath}\n\n"
            + (open ? "Arşivci çalışmaya devam etsin mi? Hayır dersen kapanır." : "Arşivci açılamadı."),
            "Arşivci", open ? MessageBoxButton.YesNo : MessageBoxButton.OK, MessageBoxImage.Error);
        reporting = false;
        if (!open) Shutdown(1);
        else if (answer == MessageBoxResult.No) MainWindow.Close();   // asks first if files are being moved
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}

/// Unexpected errors with their stack, next to settings.json. Stays on this PC; nothing sends it anywhere.
internal static class ErrorLog
{
    public static string FilePath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "hata.txt");

    public static void Write(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (new FileInfo(FilePath) is { Exists: true, Length: > 1 << 20 }) File.Delete(FilePath);   // 1 MB of old errors is plenty
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Arşivci {Updates.CurrentText}  {Environment.OSVersion}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // reporting an error must not raise another
    }
}
