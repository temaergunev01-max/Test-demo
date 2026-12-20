using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CurPlay.Services;

public sealed class Ets2Service
{
    public bool IsRunning()
    {
        return Process.GetProcessesByName("eurotrucks2").Length > 0;
    }

    public string? FindExecutable(string installPath)
    {
        var candidates = new[]
        {
            Path.Combine(installPath, "bin", "win_x64", "eurotrucks2.exe"),
            Path.Combine(installPath, "bin", "win_x86", "eurotrucks2.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    public bool TryLaunch(string installPath, out string message)
    {
        var executable = FindExecutable(installPath);
        if (executable is null)
        {
            message = "Не найден eurotrucks2.exe. Проверь путь к установленной игре.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = true
            });
            message = "Команда запуска ETS2 отправлена.";
            return true;
        }
        catch (Exception ex)
        {
            message = "Не удалось запустить ETS2: " + ex.Message;
            return false;
        }
    }
}
