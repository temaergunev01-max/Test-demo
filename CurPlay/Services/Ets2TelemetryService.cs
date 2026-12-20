using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace CurPlay.Services;

public sealed class Ets2TelemetryService : IDisposable
{
    private const string MapName = "Local\\SCSTelemetry";
    private const int MapSize = 32 * 1024;
    private MemoryMappedFile? _map;
    private MemoryMappedViewAccessor? _view;
    private readonly byte[] _buffer = new byte[MapSize];

    public static string? FindPluginPath(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            return null;

        var candidates = new[]
        {
            Path.Combine(gamePath, "bin", "win_x64", "plugins", "scs-telemetry.dll"),
            Path.Combine(gamePath, "bin", "win_x86", "plugins", "scs-telemetry.dll")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public bool TryRead(out Ets2TelemetrySnapshot? snapshot)
    {
        snapshot = null;
        try
        {
            EnsureConnected();
            if (_view is null) return false;

            _view.ReadArray(0, _buffer, 0, _buffer.Length);
            if (_buffer[0] == 0) return false;

            var timestamp = BitConverter.ToUInt64(_buffer, 8);
            if (timestamp == 0) return false;

            // Offsets below follow scsTelemetryMap_t from the exact SCS plugin source revision
            // built by the repository workflow. The previous offsets were incorrect.
            // Navigation distance is stored in metres by the SCS SDK.
            // Convert to kilometres before exposing it to the UI.
            snapshot = new Ets2TelemetrySnapshot
            {
                IsPaused = _buffer[4] != 0,
                SpeedKmh = ReadFloat(704) * 3.6f,
                Rpm = ReadFloat(708),
                FuelLitres = ReadFloat(756),
                NavigationDistanceKm = ReadFloat(816) / 1000f,
                SpeedLimitKmh = ReadFloat(824) * 3.6f,
                Gear = BitConverter.ToInt32(_buffer, 508),
                PositionX = ReadDouble(2200),
                PositionZ = ReadDouble(2216)
            };
            return true;
        }
        catch (FileNotFoundException)
        {
            Disconnect();
            return false;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            Disconnect();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            Disconnect();
            return false;
        }
        catch (IOException)
        {
            Disconnect();
            return false;
        }
        catch (ObjectDisposedException)
        {
            Disconnect();
            return false;
        }
    }

    private float ReadFloat(int offset) => BitConverter.ToSingle(_buffer, offset);
    private double ReadDouble(int offset) => BitConverter.ToDouble(_buffer, offset);

    private void EnsureConnected()
    {
        if (_view is not null) return;
        _map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
        _view = _map.CreateViewAccessor(0, MapSize, MemoryMappedFileAccess.Read);
    }

    private void Disconnect()
    {
        _view?.Dispose();
        _map?.Dispose();
        _view = null;
        _map = null;
    }

    public void Dispose() => Disconnect();
}

public sealed class Ets2TelemetrySnapshot
{
    public bool IsPaused { get; init; }
    public float SpeedKmh { get; init; }
    public float Rpm { get; init; }
    public float FuelLitres { get; init; }
    public float NavigationDistanceKm { get; init; }
    public float SpeedLimitKmh { get; init; }
    public int Gear { get; init; }
    public double PositionX { get; init; }
    public double PositionZ { get; init; }
}
