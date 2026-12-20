using System.IO.MemoryMappedFiles;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CurPlay.Services;

/// <summary>
/// Publishes the rendered truck-screen UI to a versioned local shared-memory frame.
/// The native ETS2 plugin can consume this buffer without coupling to WPF internals.
/// </summary>
public sealed class TruckScreenFramePublisher : IDisposable
{
    public const string MapName = "Local\\CurPlayTruckScreenFrame";
    public const uint Magic = 0x43504652; // "CPFR"
    public const uint ProtocolVersion = 1;
    public const int HeaderSize = 64;
    public const int MaximumWidth = 1920;
    public const int MaximumHeight = 1080;
    private const int MaximumFrameBytes = MaximumWidth * MaximumHeight * 4;
    private const long MapCapacity = HeaderSize + MaximumFrameBytes;

    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private int _sequence;
    private bool _disposed;

    public TruckScreenFramePublisher()
    {
        _map = MemoryMappedFile.CreateOrOpen(MapName, MapCapacity, MemoryMappedFileAccess.ReadWrite);
        _view = _map.CreateViewAccessor(0, MapCapacity, MemoryMappedFileAccess.ReadWrite);
    }

    /// <summary>Renders a WPF visual and publishes one PBGRA32 frame.</summary>
    public bool Publish(FrameworkElement visual)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!visual.IsLoaded || visual.ActualWidth <= 0 || visual.ActualHeight <= 0)
            return false;

        try
        {
            var dpi = VisualTreeHelper.GetDpi(visual);
            var pixelWidth = Math.Max(1, (int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX));
            var pixelHeight = Math.Max(1, (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY));
            var scale = Math.Min(1d, Math.Min((double)MaximumWidth / pixelWidth, (double)MaximumHeight / pixelHeight));
            pixelWidth = Math.Max(1, (int)Math.Round(pixelWidth * scale));
            pixelHeight = Math.Max(1, (int)Math.Round(pixelHeight * scale));

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96d, 96d, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var stride = checked(pixelWidth * 4);
            var pixels = new byte[checked(stride * pixelHeight)];
            bitmap.CopyPixels(pixels, stride, 0);

            var oddSequence = unchecked(_sequence + 1);
            if ((oddSequence & 1) == 0) oddSequence++;
            _view.Write(24, oddSequence);
            Thread.MemoryBarrier();

            _view.Write(0, Magic);
            _view.Write(4, ProtocolVersion);
            _view.Write(8, pixelWidth);
            _view.Write(12, pixelHeight);
            _view.Write(16, stride);
            _view.Write(20, pixels.Length);
            _view.Write(28, 0);
            _view.WriteArray(HeaderSize, pixels, 0, pixels.Length);

            Thread.MemoryBarrier();
            _sequence = unchecked(oddSequence + 1);
            _view.Write(24, _sequence);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _view.Dispose();
        _map.Dispose();
    }
}
