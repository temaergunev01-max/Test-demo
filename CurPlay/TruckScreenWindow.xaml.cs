using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CurPlay.Models;
using CurPlay.Services;

namespace CurPlay;

public partial class TruckScreenWindow : Window
{
    private readonly Ets2TelemetryService _telemetry = new();
    private readonly SettingsService _settingsService = new();
    private readonly TruckScreenFramePublisher _framePublisher = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _frameTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private string _currentSkin = string.Empty;

    public TruckScreenWindow()
    {
        InitializeComponent();
        RefreshSkin();
        _timer.Tick += (_, _) => RefreshTelemetry();
        _frameTimer.Tick += (_, _) => _framePublisher.Publish(ScreenRoot);
        Loaded += (_, _) =>
        {
            RefreshTelemetry();
            _frameTimer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _frameTimer.Stop();
            _framePublisher.Dispose();
            _telemetry.Dispose();
        };
        _timer.Start();
    }

    public void RefreshSkin()
    {
        var skin = _settingsService.Load().RadioSkin;
        if (string.Equals(skin, _currentSkin, StringComparison.OrdinalIgnoreCase))
            return;

        _currentSkin = skin;
        ApplySkin(skin);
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
        RefreshSkin();

        if (!_telemetry.TryRead(out Ets2TelemetrySnapshot? data) || data is null)
        {
            ConnectionText.Text = "ETS2 · ОЖИДАНИЕ";
            SpeedText.Text = "—";
            GearText.Text = "—";
            RpmText.Text = "—";
            FuelText.Text = "—";
            RouteText.Text = "Маршрут не получен";
            SpeedLimitText.Text = "— км/ч";
            return;
        }

        ConnectionText.Text = data.IsPaused ? "ETS2 · ПАУЗА" : "ETS2 · ПОДКЛЮЧЕНО";
        SpeedText.Text = Math.Max(0, data.SpeedKmh).ToString("0");
        GearText.Text = data.Gear switch
        {
            -1 => "R",
            0 => "N",
            > 0 => data.Gear.ToString(),
            _ => "—"
        };
        RpmText.Text = Math.Max(0, data.Rpm).ToString("0");
        FuelText.Text = Math.Max(0, data.FuelLitres).ToString("0") + " л";
        RouteText.Text = data.NavigationDistanceKm > 0.01f
            ? data.NavigationDistanceKm.ToString("0.0") + " км"
            : "Маршрут не задан";
        SpeedLimitText.Text = Math.Max(0, data.SpeedLimitKmh).ToString("0") + " км/ч";
    }

    public void UpdateNowPlaying(string title, string subtitle, bool isPlaying)
    {
        TrackTitleText.Text = string.IsNullOrWhiteSpace(title) ? "Ничего не воспроизводится" : title;
        TrackSubtitleText.Text = subtitle;
        PlayPauseScreenButton.Content = isPlaying ? "Ⅱ" : "▶";
    }

    public event EventHandler? PreviousTrackRequested;
    public event EventHandler? PlayPauseRequested;
    public event EventHandler? NextTrackRequested;

    private void PreviousTrack_Click(object sender, RoutedEventArgs e) => PreviousTrackRequested?.Invoke(this, EventArgs.Empty);
    private void PlayPause_Click(object sender, RoutedEventArgs e) => PlayPauseRequested?.Invoke(this, EventArgs.Empty);
    private void NextTrack_Click(object sender, RoutedEventArgs e) => NextTrackRequested?.Invoke(this, EventArgs.Empty);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
