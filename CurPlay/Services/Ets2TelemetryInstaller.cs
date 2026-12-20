using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;

namespace CurPlay.Services;

public sealed class Ets2TelemetryInstaller
{
    public async Task<TelemetryInstallResult> InstallAsync(string gamePath)
    {
        if (!SettingsService.IsValidEts2Directory(gamePath, out var validationMessage))
            return new(false, validationMessage);

        if (Process.GetProcessesByName("eurotrucks2").Length > 0)
            return new(false, "Сначала полностью закрой Euro Truck Simulator 2. После установки игру нужно будет запустить заново.");

        var x64Executable = Path.Combine(gamePath, "bin", "win_x64", "eurotrucks2.exe");
        var x86Executable = Path.Combine(gamePath, "bin", "win_x86", "eurotrucks2.exe");
        var architecture = File.Exists(x64Executable) ? "win-x64"
            : File.Exists(x86Executable) ? "win-x86"
            : null;
        var gameBin = architecture == "win-x64" ? "win_x64" : "win_x86";

        if (architecture is null)
            return new(false, "Не найден исполняемый файл ETS2 в bin\\win_x64 или bin\\win_x86.");

        var sourcePath = Path.Combine(AppContext.BaseDirectory, "Assets", "Telemetry", architecture, "scs-telemetry.dll");
        if (!File.Exists(sourcePath))
            return new(false, $"В комплекте CurPlay отсутствует телеметрия для {architecture}. Проверь целостность архива приложения.");

        var resultPath = Path.Combine(Path.GetTempPath(), $"CurPlay-telemetry-{Guid.NewGuid():N}.txt");
        var gamePathEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(gamePath)));
        var sourcePathEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(sourcePath)));
        var resultPathEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(resultPath));

        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $game = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{gamePathEncoded}}'))
            $source = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{sourcePathEncoded}}'))
            $result = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{resultPathEncoded}}'))
            try {
                $pluginDir = Join-Path $game 'bin\{{architecture}}\plugins'
                $target = Join-Path $pluginDir 'scs-telemetry.dll'
                if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Файл телеметрии CurPlay не найден.' }
                New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null
                if (Test-Path -LiteralPath $target -PathType Leaf) {
                    $oldHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
                    $newHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
                    if ($oldHash -eq $newHash) {
                        [IO.File]::WriteAllText($result, 'Телеметрия уже установлена и актуальна.')
                        exit 0
                    }
                    $backup = $target + '.curplay-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
                    Copy-Item -LiteralPath $target -Destination $backup -Force
                }
                Copy-Item -LiteralPath $source -Destination $target -Force
                [IO.File]::WriteAllText($result, 'Телеметрия успешно установлена. Резервная копия прежней DLL сохранена, если она существовала.')
                exit 0
            } catch {
                [IO.File]::WriteAllText($result, ('Ошибка установки: ' + $_.Exception.Message))
                exit 1
            }
            """;

        var encodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = powershell,
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedScript}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(startInfo);
            if (process is null)
                return new(false, "Не удалось запустить установщик с правами администратора.");

            await process.WaitForExitAsync();
            var message = File.Exists(resultPath) ? await File.ReadAllTextAsync(resultPath) : string.Empty;
            if (File.Exists(resultPath))
                File.Delete(resultPath);

            return new(process.ExitCode == 0, string.IsNullOrWhiteSpace(message)
                ? process.ExitCode == 0 ? "Телеметрия установлена." : "Установщик завершился с ошибкой. Проверь права доступа к папке ETS2."
                : message);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(false, "Установка отменена: подтверждение прав администратора не было дано.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or SecurityException)
        {
            return new(false, "Не удалось установить телеметрию: " + ex.Message);
        }
        finally
        {
            try { if (File.Exists(resultPath)) File.Delete(resultPath); } catch { }
        }
    }
}

public sealed record TelemetryInstallResult(bool Success, string Message);
