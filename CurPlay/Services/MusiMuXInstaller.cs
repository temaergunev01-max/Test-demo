using System.Net.Http;
using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace CurPlay.Services;

public static class MusiMuXInstaller
{
    private const string LatestReleaseApi = "https://api.github.com/repos/MuXolotl/MusiMuX/releases/latest";
    private const string ProductFileName = "MusiMuX.exe";
    private static readonly HttpClient Http = CreateHttpClient();

    private sealed record ReleaseAsset(string DownloadUrl, string Sha256, string Version);

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CurPlay/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<string> EnsureInstalledAsync(string? savedPath = null)
    {
        var installedPath = FindInstalledExecutable(savedPath);
        ReleaseAsset release;

        try
        {
            release = await GetLatestReleaseAsync();
        }
        catch when (installedPath is not null)
        {
            // Keep an already-installed player usable when the network is unavailable.
            return installedPath;
        }

        if (installedPath is not null && IsSameOrNewerVersion(installedPath, release.Version))
            return installedPath;

        var downloadDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CurPlay", "Dependencies");
        Directory.CreateDirectory(downloadDirectory);

        var installerPath = Path.Combine(downloadDirectory, $"MusiMuX-{release.Version}-windows-x64.exe");
        await DownloadAndVerifyAsync(release, installerPath);

        using var installer = Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/S",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = downloadDirectory
        }) ?? throw new InvalidOperationException("Не удалось запустить официальный установщик MusiMuX.");

        await installer.WaitForExitAsync();
        if (installer.ExitCode != 0)
            throw new InvalidOperationException($"Установщик MusiMuX завершился с кодом {installer.ExitCode}.");

        for (var attempt = 0; attempt < 20; attempt++)
        {
            var installed = FindInstalledExecutable(null);
            if (installed is not null && IsSameOrNewerVersion(installed, release.Version))
            {
                try { File.Delete(installerPath); } catch { }
                return installed;
            }

            await Task.Delay(500);
        }

        throw new InvalidOperationException(
            "Установщик завершился, но CurPlay не нашёл MusiMuX.exe. Возможно, установщик запросил подтверждение Windows или установка не завершилась.");
    }

    private static async Task<ReleaseAsset> GetLatestReleaseAsync()
    {
        using var response = await Http.GetAsync(LatestReleaseApi, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var document = await JsonDocument.ParseAsync(stream);
        var root = document.RootElement;

        var tag = root.GetProperty("tag_name").GetString()
            ?? throw new InvalidDataException("GitHub не вернул номер версии MusiMuX.");
        var version = tag.TrimStart('v', 'V');

        var assets = root.GetProperty("assets");
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? string.Empty;
            if (!name.EndsWith("-windows-x64.exe", StringComparison.OrdinalIgnoreCase))
                continue;

            var url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.TryGetProperty("digest", out var digestElement)
                ? digestElement.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(digest) ||
                !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("У официального установщика MusiMuX отсутствует SHA-256 для проверки.");

            return new ReleaseAsset(url, digest["sha256:".Length..].ToLowerInvariant(), version);
        }

        throw new FileNotFoundException("В последнем релизе MusiMuX не найден установщик Windows x64.");
    }

    private static async Task DownloadAndVerifyAsync(ReleaseAsset release, string destination)
    {
        if (File.Exists(destination))
        {
            var existingHash = await ComputeSha256Async(destination);
            if (string.Equals(existingHash, release.Sha256, StringComparison.OrdinalIgnoreCase))
                return;

            File.Delete(destination);
        }

        var temporaryPath = destination + ".download";
        try
        {
            using var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                await source.CopyToAsync(target);

            var actualHash = await ComputeSha256Async(temporaryPath);
            if (!string.Equals(actualHash, release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Проверка SHA-256 установщика MusiMuX не пройдена. Файл не будет запущен.");

            File.Move(temporaryPath, destination, true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }
    }

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var file = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(file);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsSameOrNewerVersion(string executable, string requiredVersion)
    {
        var fileVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion
            ?? FileVersionInfo.GetVersionInfo(executable).FileVersion
            ?? string.Empty;

        var normalized = new string(fileVersion.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray());
        if (!Version.TryParse(normalized, out var installed) ||
            !Version.TryParse(requiredVersion, out var required))
            return true;

        return installed >= required;
    }

    private static string? FindInstalledExecutable(string? savedPath)
    {
        var candidates = new List<string>();

        void AddExecutable(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var cleaned = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            var comma = cleaned.LastIndexOf(',');
            if (comma > 0 && int.TryParse(cleaned[(comma + 1)..], out _))
                cleaned = cleaned[..comma].Trim().Trim('"');
            if (File.Exists(cleaned) && cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                candidates.Add(cleaned);
        }

        void AddFromDirectory(string? directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            var root = Environment.ExpandEnvironmentVariables(directory);
            if (!Directory.Exists(root)) return;

            AddExecutable(Path.Combine(root, ProductFileName));
            AddExecutable(Path.Combine(root, "app", ProductFileName));

            // Some Tauri/NSIS builds place the app executable one directory below the install root.
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, ProductFileName, SearchOption.AllDirectories)
                             .Take(100))
                    AddExecutable(file);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                // Keep checking other known installation locations.
            }
        }

        AddExecutable(savedPath);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AddFromDirectory(Path.Combine(local, "MusiMuX"));
        AddFromDirectory(Path.Combine(local, "Programs", "MusiMuX"));

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        AddFromDirectory(Path.Combine(programFiles, "MusiMuX"));

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        AddFromDirectory(Path.Combine(programFilesX86, "MusiMuX"));

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);

                    // Windows App Paths registration is the most direct executable lookup.
                    using (var appPath = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MusiMuX.exe"))
                    {
                        AddExecutable(appPath?.GetValue(null) as string);
                        AddExecutable(appPath?.GetValue("Path") as string is string appDirectory
                            ? Path.Combine(appDirectory, ProductFileName)
                            : null);
                    }

                    using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall is null) continue;

                    foreach (var subKeyName in uninstall.GetSubKeyNames())
                    {
                        using var item = uninstall.OpenSubKey(subKeyName);
                        var displayName = item?.GetValue("DisplayName") as string;
                        if (displayName is null || !displayName.Contains("MusiMuX", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var installLocation = item?.GetValue("InstallLocation") as string;
                        var displayIcon = item?.GetValue("DisplayIcon") as string;
                        var uninstallString = item?.GetValue("UninstallString") as string;

                        AddFromDirectory(installLocation);
                        AddExecutable(displayIcon);

                        if (!string.IsNullOrWhiteSpace(uninstallString))
                        {
                            var uninstallExe = uninstallString.Trim().Trim('"').Split('"')[0];
                            if (File.Exists(uninstallExe))
                                AddFromDirectory(Path.GetDirectoryName(uninstallExe));
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    // Continue with the remaining registry view and known install paths.
                }
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }
}
