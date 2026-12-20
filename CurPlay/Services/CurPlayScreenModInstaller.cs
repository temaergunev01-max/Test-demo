using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using CurPlay.Models;

namespace CurPlay.Services;

/// <summary>
/// Builds a normal ETS2 Mod Manager package from the user's installed 1.43 GPS UI script.
/// The in-game renderer then replaces the package's unique 1280x721 texture with live CurPlay frames.
/// </summary>
public sealed class CurPlayScreenModInstaller
{
    private const int FrameWidth = 1280;
    private const int FrameHeight = 720;
    private const int TextureHeight = 721;
    private const string ScreenDirectory = "material/ui/curplay";
    private const string TextureName = "screen";
    private const string ModFileName = "curplay_screen.scs";
    private static readonly string[] CandidateGpsScripts =
    [
        "ui/gps.sii",
        "ui/dashboard/daf_2021_gps.sii",
        "ui/dashboard/daf_xf_electric_gps.sii",
        "ui/dashboard/daf_xf_electric_uk_gps.sii",
        "ui/dashboard/daf_xd_gps.sii",
        "ui/dashboard/volvo_fh_2021_gps.sii",
        "ui/dashboard/volvo_fh_2021_mph_gps.sii"
    ];

    public async Task<ScreenModInstallResult> InstallAsync(string gamePath)
    {
        if (!SettingsService.IsValidEts2Directory(gamePath, out var validation))
            return new(false, validation);
        if (Process.GetProcessesByName("eurotrucks2").Length > 0)
            return new(false, "Сначала полностью закрой Euro Truck Simulator 2. После установки мод нужно будет включить в менеджере модов.");

        try
        {
            var gpsScripts = await Task.Run(() => ReadInstalledGpsScripts(gamePath));
            if (!gpsScripts.TryGetValue("ui/gps.sii", out _))
                return new(false, "Не удалось найти ui/gps.sii в архивах установленной ETS2 1.43.");

            var patchedScripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (scriptPath, scriptText) in gpsScripts)
            {
                try
                {
                    patchedScripts[scriptPath] = PatchGpsScript(scriptText, GetShownPart(scriptPath));
                }
                catch (InvalidDataException) when (!string.Equals(scriptPath, "ui/gps.sii", StringComparison.OrdinalIgnoreCase))
                {
                    // A truck-specific UI layout may use a different SII structure; leave that layout untouched.
                }
            }
            if (!patchedScripts.ContainsKey("ui/gps.sii"))
                return new(false, "В ui/gps.sii не найдена совместимая группа экрана; мод не был установлен.");

            var modDirectory = Path.Combine(gamePath, "mod");
            Directory.CreateDirectory(modDirectory);
            var target = Path.Combine(modDirectory, ModFileName);
            var temporary = target + ".partial";
            if (File.Exists(temporary)) File.Delete(temporary);

            try
            {
                BuildModArchive(temporary, patchedScripts);
                if (File.Exists(target))
                {
                    var backup = target + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                    File.Move(target, backup);
                }
                File.Move(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            return new(true,
                "Мод штатного GPS-экрана CurPlay установлен в папку mod. Теперь включи «CurPlay — экран грузовика» в менеджере модов ETS2 и поставь его выше модов, меняющих ui/gps.sii. После этого запускай игру вместе с CurPlay.");
        }
        catch (NotSupportedException ex)
        {
            return new(false, "Архивы игры не соответствуют ожидаемому формату ETS2 1.43: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return new(false, "Не удалось собрать мод штатного экрана CurPlay: " + ex.Message);
        }
    }

    private static Dictionary<string, string> ReadInstalledGpsScripts(string gamePath)
    {
        var archives = Directory.EnumerateFiles(gamePath, "*.scs", SearchOption.TopDirectoryOnly)
            .OrderBy(path => string.Equals(Path.GetFileName(path), "base.scs", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var archivePath in archives)
        {
            try
            {
                using var archive = new ScsHashFsV1Reader(archivePath);
                foreach (var scriptPath in CandidateGpsScripts)
                {
                    var bytes = archive.ReadFile(scriptPath);
                    if (bytes is not null)
                        found[scriptPath] = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
                }
            }
            catch (NotSupportedException) when (!string.Equals(Path.GetFileName(archivePath), "base.scs", StringComparison.OrdinalIgnoreCase))
            {
                // A later-version DLC archive is irrelevant to the base 1.43 generic GPS script.
            }
            catch (InvalidDataException) when (!string.Equals(Path.GetFileName(archivePath), "base.scs", StringComparison.OrdinalIgnoreCase))
            {
                // Skip an unrelated or damaged optional archive; the base archive remains the source of truth.
            }
        }
        return found;
    }

    private static void BuildModArchive(string path, IReadOnlyDictionary<string, string> patchedGpsScripts)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8);
        AddText(zip, "manifest.sii", """
            SiiNunit
            {
            mod_package : .package_name
            {
                package_version: "1.0"
                display_name: "CurPlay — экран грузовика"
                author: "CurPlay"
                category[]: "ui"
                description_file: "description.txt"
                mp_mod_optional: true
            }
            }
            """);
        AddText(zip, "description.txt", "CurPlay stock GPS screen texture. Requires CurPlay and CurPlayScreenBridge.dll.\n");
        foreach (var script in patchedGpsScripts.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            AddText(zip, script.Key, script.Value);
        AddText(zip, $"{ScreenDirectory}/{TextureName}.mat", """
            effect : "ui.rfx"
            {
                texture : "texture"
                {
                    source : "screen.tobj"
                    u_address : clamp
                    v_address : clamp
                    mip_filter : none
                }
            }
            """);
        AddBytes(zip, $"{ScreenDirectory}/{TextureName}.tobj", BuildTobj($"/{ScreenDirectory}/{TextureName}.dds"));
        AddBytes(zip, $"{ScreenDirectory}/{TextureName}.dds", BuildDds(FrameWidth, TextureHeight));
    }

    private static void AddText(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void AddBytes(ZipArchive zip, string name, byte[] content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static byte[] BuildTobj(string ddsPath)
    {
        byte[] header =
        [
            0x01, 0x0A, 0xB1, 0x70, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0x01, 0, 0, 0, 0x02, 0, 0x01, 0x01, 0x02, 0, 0x02, 0x02,
            0, 0, 0, 0, 0, 0x01, 0, 0
        ];
        using var output = new MemoryStream();
        output.Write(header);
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        var path = Encoding.UTF8.GetBytes(ddsPath);
        writer.Write((uint)path.Length);
        writer.Write(0u);
        writer.Write(path);
        return output.ToArray();
    }

    private static byte[] BuildDds(int width, int height)
    {
        var header = new byte[148];
        "DDS "u8.CopyTo(header);
        WriteU32(header, 4, 124);
        WriteU32(header, 8, 0x1007);
        WriteU32(header, 12, (uint)height);
        WriteU32(header, 16, (uint)width);
        WriteU32(header, 76, 32);
        WriteU32(header, 80, 0x4);
        "DX10"u8.CopyTo(header.AsSpan(84, 4));
        WriteU32(header, 108, 0x1000);
        WriteU32(header, 128, 91); // DXGI_FORMAT_B8G8R8A8_UNORM_SRGB
        WriteU32(header, 132, 3);  // D3D10_RESOURCE_DIMENSION_TEXTURE2D
        WriteU32(header, 136, 0);
        WriteU32(header, 140, 1);
        WriteU32(header, 144, 0);

        var pixels = new byte[checked(width * height * 4)];
        var result = new byte[header.Length + pixels.Length];
        Buffer.BlockCopy(header, 0, result, 0, header.Length);
        Buffer.BlockCopy(pixels, 0, result, header.Length, pixels.Length);
        return result;
    }

    private static void WriteU32(byte[] target, int offset, uint value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(offset, 4), value);

    private sealed record UiBlock(string Kind, string Name, int Start, int End);

    private readonly record struct ShownPart(double Left, double Right, double Top, double Bottom);

    private static ShownPart GetShownPart(string scriptPath) => scriptPath switch
    {
        "ui/dashboard/daf_2021_gps.sii" or "ui/dashboard/daf_xf_electric_gps.sii"
            or "ui/dashboard/daf_xf_electric_uk_gps.sii" or "ui/dashboard/daf_xd_gps.sii"
            => new ShownPart(0.0025, 0.9975, 0.0, 1.0),
        "ui/dashboard/volvo_fh_2021_gps.sii" or "ui/dashboard/volvo_fh_2021_mph_gps.sii"
            => new ShownPart(0.0054, 0.9946, 0.0055, 0.9945),
        _ => new ShownPart(0.005, 0.995, 0.122, 0.735)
    };

    private static string PatchGpsScript(string text, ShownPart shown)
    {
        const string groupId = "100";
        const string element = "_nameless.curplay.screen";
        if (text.Contains(element, StringComparison.Ordinal))
            return text;

        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(new[] { newline }, StringSplitOptions.None);
        var blocks = FindBlocks(lines);
        var group = blocks.FirstOrDefault(block =>
            block.Kind == "ui::group" && GetField(lines, block, "id") == groupId)
            ?? throw new InvalidDataException("В ui/gps.sii не найдена группа экрана с id 100.");

        var countText = GetField(lines, group, "my_children") ?? "0";
        if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 0)
            throw new InvalidDataException("В GPS-группе некорректное поле my_children.");

        var l = ParseCoordinate(GetField(lines, group, "coords_l"), "coords_l");
        var r = ParseCoordinate(GetField(lines, group, "coords_r"), "coords_r");
        var t = ParseCoordinate(GetField(lines, group, "coords_t"), "coords_t");
        var b = ParseCoordinate(GetField(lines, group, "coords_b"), "coords_b");

        var left = RoundCoord(l + (r - l) * shown.Left);
        var right = RoundCoord(l + (r - l) * shown.Right);
        var top = t - (t - b) * shown.Top;
        var bottom = t - (t - b) * shown.Bottom;
        bottom = top - (top - bottom) * TextureHeight / FrameHeight;
        var topValue = RoundCoord(top);
        var bottomValue = RoundCoord(bottom);

        var body = new List<string>();
        var childAdded = false;
        for (var index = group.Start + 1; index < group.End; index++)
        {
            var line = lines[index];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("my_children:", StringComparison.Ordinal))
            {
                var indent = line[..(line.Length - line.TrimStart().Length)];
                line = indent + "my_children: " + (count + 1).ToString(CultureInfo.InvariantCulture);
            }
            body.Add(line);

            var after = count == 0
                ? trimmed.StartsWith("my_children:", StringComparison.Ordinal)
                : trimmed.StartsWith($"my_children[{count - 1}]:", StringComparison.Ordinal);
            if (after)
            {
                var indent = line[..(line.Length - line.TrimStart().Length)];
                body.Add(indent + $"my_children[{count}]: {element}");
                childAdded = true;
            }
        }
        if (!childAdded)
            throw new InvalidDataException("Не удалось добавить CurPlay в список дочерних элементов GPS-группы.");

        var output = new List<string>(lines.Length + 24);
        output.AddRange(lines.Take(group.Start + 1));
        output.AddRange(body);
        output.Add(lines[group.End]);
        output.AddRange(lines.Skip(group.End + 1));
        output.AddRange(new[]
        {
            "",
            $"ui::text : {element} {{",
            $" text: \"<img src=/{ScreenDirectory}/{TextureName}.mat xscale=stretch yscale=stretch>\"",
            $" coords_l: {left}",
            $" coords_r: {right}",
            $" coords_t: {topValue}",
            $" coords_b: {bottomValue}",
            " area_l: 1",
            " area_r: 0",
            " area_t: 0",
            " area_b: 1",
            " id: 0",
            " layer: 100",
            " tab: -1",
            " pointer: -1",
            $" my_parent: {group.Name}",
            "}"
        });
        return string.Join(newline, output);
    }

    private static List<UiBlock> FindBlocks(string[] lines)
    {
        var result = new List<UiBlock>();
        string? kind = null;
        string? name = null;
        var start = -1;
        for (var index = 0; index < lines.Length; index++)
        {
            if (start < 0)
            {
                if (TryBlockHeader(lines[index], out var foundKind, out var foundName))
                {
                    kind = foundKind;
                    name = foundName;
                    start = index;
                }
            }
            else if (lines[index].Trim() == "}")
            {
                result.Add(new UiBlock(kind!, name!, start, index));
                kind = null;
                name = null;
                start = -1;
            }
        }
        return result;
    }

    private static bool TryBlockHeader(string line, out string kind, out string name)
    {
        kind = name = string.Empty;
        var rest = line.TrimEnd();
        if (!rest.EndsWith('{')) return false;
        rest = rest[..^1].TrimEnd();
        var split = rest.IndexOf(" : ", StringComparison.Ordinal);
        if (split <= 0) return false;
        kind = rest[..split];
        name = rest[(split + 3)..];
        return kind.StartsWith("ui::", StringComparison.Ordinal)
            && name.Length > 0
            && !name.Any(char.IsWhiteSpace);
    }

    private static string? GetField(string[] lines, UiBlock block, string field)
    {
        for (var index = block.Start + 1; index < block.End; index++)
        {
            var trimmed = lines[index].Trim();
            var split = trimmed.IndexOf(':');
            if (split < 0) continue;
            if (trimmed[..split] == field) return trimmed[(split + 1)..].Trim();
        }
        return null;
    }

    private static double ParseCoordinate(string? value, string name)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            || !double.IsFinite(result))
            throw new InvalidDataException($"В GPS-группе некорректная координата {name}.");
        return result;
    }

    private static string RoundCoord(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
}

public sealed record ScreenModInstallResult(bool Success, string Message);
