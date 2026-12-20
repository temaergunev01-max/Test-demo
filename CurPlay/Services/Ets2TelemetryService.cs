using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace CurPlay.Services;

public sealed class Ets2TelemetryService : IDisposable
{
    private const string MapName = "Local\\SCSTelemetry";
    private const int MapSize = 32 * 1024;

    // Offsets are relative to scsTelemetryMap_t in the exact SCS plugin header
    // revision used by this repository's build workflow.
    private const int SdkActiveOffset = 0;
    private const int PausedOffset = 4;
    private const int TimestampOffset = 8;
    private const int GearOffset = 504;
    private const int DashboardGearOffset = 508;
    private const int SpeedOffset = 948;
    private const int EngineRpmOffset = 952;
    private const int FuelLitresOffset = 1000;
    private const int RouteDistanceMetresOffset = 1060;
    private const int SpeedLimitOffset = 1068;
    private const int PositionXOffset = 2200;
    private const int PositionZOffset = 2216;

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
            if (_view is null)
                return false;

            _view.ReadArray(0, _buffer, 0, _buffer.Length);

            // Never interpret an uninitialized or inactive shared-memory map.
            if (_buffer[SdkActiveOffset] == 0
                || BitConverter.ToUInt64(_buffer, TimestampOffset) == 0)
                return false;

            var speed = ReadFloat(SpeedOffset);
            var rpm = ReadFloat(EngineRpmOffset);
            var fuel = ReadFloat(FuelLitresOffset);
            var routeMetres = ReadFloat(RouteDistanceMetresOffset);
            var speedLimit = ReadFloat(SpeedLimitOffset);

            // Reject invalid fields rather than displaying unrelated struct data
            // as believable truck telemetry.
            if (!InRange(speed, 0f, 250f)
                || !InRange(rpm, 0f, 10000f)
                || !InRange(fuel, 0f, 3000f)
                || !InRange(routeMetres, 0f, 3000000f)
                || !InRange(speedLimit, 0f, 200f))
                return false;

            var gear = BitConverter.ToInt32(_buffer, GearOffset);
            if (gear is < -1 or > 32)
                gear = BitConverter.ToInt32(_buffer, DashboardGearOffset);
            if (gear is < -1 or > 32)
                gear = 0;

            snapshot = new Ets2TelemetrySnapshot
            {
                IsPaused = _buffer[PausedOffset] != 0,
                SpeedKmh = speed * 3.6f,
                Rpm = rpm,
                FuelLitres = fuel,
                NavigationDistanceKm = routeMetres / 1000f,
                SpeedLimitKmh = speedLimit * 3.6f,
                Gear = gear,
                PositionX = ReadDouble(PositionXOffset),
                PositionZ = ReadDouble(PositionZOffset)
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

    private static bool InRange(float value, float min, float max) =>
        float.IsFinite(value) && value >= min && value <= max;

    private float ReadFloat(int offset) => BitConverter.ToSingle(_buffer, offset);
    private double ReadDouble(int offset) => BitConverter.ToDouble(_buffer, offset);

    private void EnsureConnected()
    {
        if (_view is not null)
            return;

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
