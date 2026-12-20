using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace CurPlay;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CrashLog.Write("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write("DispatcherUnhandledException", args.Exception);
            MessageBox.Show("В CurPlay произошла ошибка. Журнал: " + CrashLog.LogPath,
                "CurPlay — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Application startup", ex);
            MessageBox.Show("CurPlay не удалось запустить. Журнал: " + CrashLog.LogPath +
                "\n\n" + ex.Message, "CurPlay — запуск не выполнен",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }
}

internal static class CrashLog
{
    private static readonly object Sync = new();
    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CurPlay", "Logs", "crash.log");

    public static void Write(string source, Exception? exception)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                var details = new StringBuilder()
                    .AppendLine()
                    .AppendLine("============================================================")
                    .AppendLine(DateTimeOffset.Now.ToString("O"))
                    .AppendLine("Source: " + source)
                    .AppendLine("OS: " + Environment.OSVersion)
                    .AppendLine("64-bit process: " + Environment.Is64BitProcess)
                    .AppendLine("Runtime: " + Environment.Version)
                    .AppendLine(exception?.ToString() ?? "No exception details available.")
                    .ToString();
                File.AppendAllText(LogPath, details, Encoding.UTF8);
            }
        }
        catch { }
    }
}
