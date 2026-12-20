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

        var assetDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Telemetry", architecture);
        var telemetrySource = Path.Combine(assetDirectory, "scs-telemetry.dll");
        var bridgeSource = Path.Combine(assetDirectory, "CurPlayScreenBridge.dll");
        if (!File.Exists(telemetrySource) || !File.Exists(bridgeSource))
            return new(false, $"В комплекте CurPlay отсутствует телеметрия или CurPlayScreenBridge для {architecture}. Проверь целостность архива приложения.");

        var resultPath = Path.Combine(Path.GetTempPath(), $"CurPlay-telemetry-{Guid.NewGuid():N}.txt");
        var gamePathEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(gamePath)));
        var telemetrySourceEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(telemetrySource)));
        var bridgeSourceEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(bridgeSource)));
        var resultPathEncoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(resultPath));

        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $game = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{gamePathEncoded}}'))
            $telemetrySource = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{telemetrySourceEncoded}}'))
            $bridgeSource = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{bridgeSourceEncoded}}'))
            $result = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{resultPathEncoded}}'))
            try {
                $pluginDir = Join-Path $game 'bin\{{gameBin}}\plugins'
                New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null

                $items = @(
                    @{ Source = $telemetrySource; Name = 'scs-telemetry.dll' },
                    @{ Source = $bridgeSource; Name = 'CurPlayScreenBridge.dll' }
                )
                $installed = @()
                foreach ($item in $items) {
                    if (-not (Test-Path -LiteralPath $item.Source -PathType Leaf)) {
                        throw ('Не найден файл плагина: ' + $item.Source)
                    }
                    $target = Join-Path $pluginDir $item.Name
                    $newHash = (Get-FileHash -LiteralPath $item.Source -Algorithm SHA256).Hash
                    if (Test-Path -LiteralPath $target -PathType Leaf) {
                        $oldHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
                        if ($oldHash -eq $newHash) {
                            $installed += ($item.Name + ': актуален')
                            continue
                        }
                        $backup = $target + '.curplay-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
                        Copy-Item -LiteralPath $target -Destination $backup -Force
                    }
                    Copy-Item -LiteralPath $item.Source -Destination $target -Force
                    $targetHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
                    if ($targetHash -ne $newHash) { throw ('Проверка копии не пройдена: ' + $item.Name) }
                    $installed += ($item.Name + ': установлен')
                }
                [IO.File]::WriteAllText($result, ('Плагины CurPlay установлены. ' + ($installed -join '; ') + '. После запуска ETS2 диагностический журнал появится в Documents\\Euro Truck Simulator 2\\CurPlayScreenBridge.log. Резервные копии прежних DLL сохранены, если они существовали.'))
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
                ? process.ExitCode == 0 ? "Плагины CurPlay установлены." : "Установщик завершился с ошибкой. Проверь права доступа к папке ETS2."
                : message);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new(false, "Установка отменена: подтверждение прав администратора не было дано.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or SecurityException)
        {
            return new(false, "Не удалось установить плагины CurPlay: " + ex.Message);
        }
        finally
        {
            try { if (File.Exists(resultPath)) File.Delete(resultPath); } catch { }
        }
    }
}

public sealed record TelemetryInstallResult(bool Success, string Message);
