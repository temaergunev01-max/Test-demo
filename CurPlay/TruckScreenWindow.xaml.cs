using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CurPlay.Models;
using CurPlay.Services;

namespace CurPlay;

public partial class TruckScreenWindow : Window
{
    private readonly Ets2TelemetryService _telemetry = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public TruckScreenWindow()
    {
        InitializeComponent();
        ApplySkin(new SettingsService().Load().RadioSkin);
        _timer.Tick += (_, _) => RefreshTelemetry();
        Loaded += (_, _) => RefreshTelemetry();
        Closed += (_, _) => { _timer.Stop(); _telemetry.Dispose(); };
        _timer.Start();
    }

    private void ApplySkin(string skin)
    {
        var colors = skin switch
        {
            "Classic" => new[] { "#111315", "#202326", "#303438", "#E6A84A", "#A9A39A", "#F5F0E7" },
            "Minimal" => new[] { "#05090D", "#0A1118", "#101B24", "#66D9C5", "#78909C", "#E8F1F5" },
            _ => new[] { "#07111A", "#101E2B", "#142333", "#58D6B4", "#91A5B8", "#F2F5F7" }
        };
        var background = Brush(colors[0]);
        var header = Brush(colors[1]);
        var panel = Brush(colors[2]);
        var accent = Brush(colors[3]);
        var muted = Brush(colors[4]);
        var foreground = Brush(colors[5]);
        ScreenRoot.Background = background;
        HeaderPanel.Background = header;
        FooterPanel.Background = header;
        MediaPanel.Background = panel;
        TelemetryPanel.Background = panel;
        AlbumPanel.Background = header;
        SkinNameText.Text = "SKIN · " + skin.ToUpperInvariant();
        SkinNameText.Foreground = accent;
        TrackTitleText.Foreground = foreground;
        TrackSubtitleText.Foreground = muted;
        ConnectionText.Foreground = muted;
        SpeedText.Foreground = foreground;
        GearText.Foreground = foreground;
        RpmText.Foreground = foreground;
        FuelText.Foreground = foreground;
        SpeedLimitText.Foreground = foreground;
        RouteText.Foreground = accent;
    }

    private static SolidColorBrush Brush(string value) =>
        new((Color)ColorConverter.ConvertFromString(value)!);

    private void RefreshTelemetry()
    {
        if (!_telemetry.TryRead(out Ets2TelemetrySnapshot? data) || data is null)
        {
            ConnectionText.Text = "ETS2 · ОЖИДАНИЕ";
            return;
        }

        ConnectionText.Text = data.IsPaused ? "ETS2 · ПАУЗА" : "ETS2 · ПОДКЛЮЧЕНО";
        SpeedText.Text = Math.Max(0, data.SpeedKmh).ToString("0");
        GearText.Text = data.Gear.ToString();
        RpmText.Text = Math.Max(0, data.Rpm).ToString("0");
        FuelText.Text = Math.Max(0, data.FuelLitres).ToString("0") + " л";
        RouteText.Text = Math.Max(0, data.NavigationDistanceKm).ToString("0.0") + " км";
        SpeedLimitText.Text = Math.Max(0, data.SpeedLimitKmh).ToString("0") + " км/ч";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}