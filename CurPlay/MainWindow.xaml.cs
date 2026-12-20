using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using CurPlay.Models;
using System.Windows.Threading;
using CurPlay.Services;
using Microsoft.Web.WebView2.Core;
using TagFile = TagLib.File;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;

namespace CurPlay;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly DispatcherTimer _gameStatusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Ets2TelemetryService _telemetryService = new();
    private readonly Ets2TelemetryInstaller _telemetryInstaller = new();
    private readonly CurPlayScreenModInstaller _screenModInstaller = new();
    private readonly DispatcherTimer _playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _updatingPlaybackProgress;
    private bool _browserInitialized;
    private readonly List<string> _musicFiles = [];
    private readonly List<MusicTrack> _musicTracks = [];
    private int _currentTrackIndex = -1;
    private readonly List<RadioStation> _radioStations = new();
    private static readonly HttpClient RadioHttpClient = CreateRadioHttpClient();
    private bool _radioCatalogLoaded;
    private readonly LibVLC? _radioLibVlc;
    private readonly MediaPlayer? _radioMediaPlayer;
    private TruckScreenWindow? _truckScreenWindow;

    private static HttpClient CreateRadioHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CurPlay/1.0 (Windows desktop radio player)");
        return client;
    }
    private bool _showRadioFavorites;

    public MainWindow()
    {
        InitializeComponent();
        try
        {
            Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
            _radioLibVlc = new LibVLC("--network-caching=2500", "--live-caching=2500", "--http-reconnect");
            _radioMediaPlayer = new MediaPlayer(_radioLibVlc);
            _radioMediaPlayer.Playing += (_, _) => Dispatcher.BeginInvoke(() => RadioStatusText.Text = "В эфире · поток воспроизводится.");
            _radioMediaPlayer.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() => RadioStatusText.Text = "Эта станция не отвечает или её поток недоступен. Выбери другую станцию.");
        }
        catch (Exception ex)
        {
            _radioLibVlc = null;
            _radioMediaPlayer = null;
            CrashLog.Write("LibVLC initialization", ex);
            RadioStatusText.Text = "Аудиодвижок VLC не запустился. Подробности записаны в журнал.";
        }
        LoadAppearanceAndMusic();
        InitializeRadioStations();
        _gameStatusTimer.Tick += (_, _) =>
        {
            RefreshGameStatus();
            RefreshTelemetry();
        };
        _playbackTimer.Tick += (_, _) => UpdatePlaybackProgress();
        Loaded += async (_, _) =>
        {
            RefreshGameStatus();
            EnsureTruckScreenPublisher();
            await LoadRadioCatalogAsync();
        };
        Closed += (_, _) =>
        {
            _gameStatusTimer.Stop();
            _playbackTimer.Stop();
            _radioMediaPlayer?.Stop();
            _radioMediaPlayer?.Dispose();
            _radioLibVlc?.Dispose();
            _truckScreenWindow?.Close();
            _telemetryService.Dispose();
        };
        _gameStatusTimer.Start();
    }

    private void EnsureTruckScreenPublisher()
    {
        var gamePath = _settingsService.Load().Ets2InstallPath;
        if (string.IsNullOrWhiteSpace(gamePath))
            return;

        var modPath = Path.Combine(gamePath, "mod", "curplay_screen.scs");
        var telemetryPath = Ets2TelemetryService.FindPluginPath(gamePath);
        var bridgePath = telemetryPath is null
            ? null
            : Path.Combine(Path.GetDirectoryName(telemetryPath)!, "CurPlayScreenBridge.dll");
        if (!File.Exists(modPath) || bridgePath is null || !File.Exists(bridgePath))
            return;

        if (_truckScreenWindow is null)
        {
            _truckScreenWindow = new TruckScreenWindow();
            _truckScreenWindow.Closed += (_, _) => _truckScreenWindow = null;
        }

        // Load the WPF visual tree and start its frame publisher without keeping a second window on the desktop.
        if (!_truckScreenWindow.IsVisible)
        {
            _truckScreenWindow.Show();
            _truckScreenWindow.Hide();
        }
    }

    private void OpenTruckScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_truckScreenWindow is null)
        {
            _truckScreenWindow = new TruckScreenWindow();
            _truckScreenWindow.Closed += (_, _) => _truckScreenWindow = null;
        }

        if (!_truckScreenWindow.IsVisible)
            _truckScreenWindow.Show();

        if (_truckScreenWindow.WindowState == WindowState.Minimized)
            _truckScreenWindow.WindowState = WindowState.Normal;

        _truckScreenWindow.Activate();
    }

    private void Navigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string page)
            ShowPage(page);
    }

    private void AppTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string page)
            ShowPage(page);
    }

    private void ShowPage(string page)
    {
        if (page == "Настройки") { OpenSettings(); return; }

        PageTitle.Text = page == "Главная" ? "Добро пожаловать в CurPlay" : page;
        PageSubtitle.Text = page switch
        {
            "Главная" => "Мультимедиа-панель для твоего грузовика",
            "Карты" => "Игровая карта ETS2 и навигация",
            "Музыка" => "Локальный плеер — музыка без подписки",
            "VK Музыка" => "Музыкальное приложение CurPlay",
            "Радио" => "Собственный каталог и аудиоплеер CurPlay",
            "VK Видео" => "Видеоприложение CurPlay",
            "Браузер" => "Интернет-браузер CurPlay",
            "Погода" => "Погодная панель CurPlay",
            _ => "Мультимедиа-панель CurPlay"
        };

        HomePage.Visibility = page == "Главная" ? Visibility.Visible : Visibility.Collapsed;
        PlayerPage.Visibility = page == "Музыка" ? Visibility.Visible : Visibility.Collapsed;
        OnlineMusicPage.Visibility = page == "VK Музыка" ? Visibility.Visible : Visibility.Collapsed;
        MapPage.Visibility = page == "Карты" ? Visibility.Visible : Visibility.Collapsed;
        RadioPage.Visibility = page == "Радио" ? Visibility.Visible : Visibility.Collapsed;
        VideoPage.Visibility = page == "VK Видео" ? Visibility.Visible : Visibility.Collapsed;
        WeatherPage.Visibility = page == "Погода" ? Visibility.Visible : Visibility.Collapsed;
        BrowserPage.Visibility = page == "Браузер" ? Visibility.Visible : Visibility.Collapsed;

        if (page == "Браузер")
            _ = NavigateToPageAsync(page);
        if (page == "Радио")
        {
            RadioStationsList.SelectedIndex = -1;
            RefreshRadioStations();
        }
    }

    private static string GetPageUrl(string page) => page switch
    {
        "Карты" => "https://yandex.ru/maps",
        
        "Радио" => "https://top-radio.ru",
        "VK Видео" => "https://vkvideo.ru",
        "Погода" => "https://yandex.ru/pogoda",
        "Браузер" => "https://ya.ru",
        _ => "https://ya.ru"
    };

    private async Task EnsureBrowserInitializedAsync()
    {
        if (_browserInitialized)
            return;

        BrowserStatusText.Text = "Запускаем встроенный браузер...";
        await EmbeddedBrowser.EnsureCoreWebView2Async();

        var core = EmbeddedBrowser.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.SourceChanged += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                if (EmbeddedBrowser.Source is not null)
                    AddressBar.Text = EmbeddedBrowser.Source.ToString();
            });
        };
        core.NavigationCompleted += (_, args) =>
        {
            Dispatcher.Invoke(() =>
            {
                BrowserStatusText.Text = args.IsSuccess
                    ? "Страница загружена"
                    : "Не удалось загрузить страницу. Проверь интернет-соединение.";
            });
        };

        _browserInitialized = true;
    }

    private async Task NavigateToPageAsync(string page)
    {
        var url = GetPageUrl(page);
        AddressBar.Text = url;

        try
        {
            await EnsureBrowserInitializedAsync();
            EmbeddedBrowser.CoreWebView2.Navigate(url);
            BrowserStatusText.Text = "Загружаем " + page + "...";
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = "Встроенный браузер не запустился: " + ex.Message;
            MessageBox.Show(
                "Не удалось запустить встроенный браузер CurPlay. Проверь наличие Microsoft Edge WebView2 Runtime.\n\n" + ex.Message,
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task NavigateToAddressAsync(string address)
    {
        var value = address.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (!value.Contains("://", StringComparison.Ordinal))
            value = "https://" + value;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show("Можно открывать только веб-адреса HTTP и HTTPS.",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            await EnsureBrowserInitializedAsync();
            EmbeddedBrowser.CoreWebView2.Navigate(uri.ToString());
            BrowserStatusText.Text = "Загружаем страницу...";
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = "Ошибка браузера: " + ex.Message;
        }
    }

    private void BrowserGo_Click(object sender, RoutedEventArgs e) =>
        _ = NavigateToAddressAsync(AddressBar.Text);

    private void AddressBar_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = NavigateToAddressAsync(AddressBar.Text);
        }
    }

    private void BrowserBack_Click(object sender, RoutedEventArgs e)
    {
        if (_browserInitialized && EmbeddedBrowser.CoreWebView2.CanGoBack)
            EmbeddedBrowser.CoreWebView2.GoBack();
    }

    private void BrowserForward_Click(object sender, RoutedEventArgs e)
    {
        if (_browserInitialized && EmbeddedBrowser.CoreWebView2.CanGoForward)
            EmbeddedBrowser.CoreWebView2.GoForward();
    }

    private void BrowserReload_Click(object sender, RoutedEventArgs e)
    {
        if (_browserInitialized)
            EmbeddedBrowser.CoreWebView2.Reload();
    }


    private async Task NavigateServiceAsync(Microsoft.Web.WebView2.Wpf.WebView2 view, string url, string serviceName)
    {
        try
        {
            await view.EnsureCoreWebView2Async();
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = true;
            core.Navigate(url);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось открыть {serviceName} внутри CurPlay. Проверь наличие Microsoft Edge WebView2 Runtime и подключение к интернету.\n\n{ex.Message}",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }


    private void InitializeRadioStations()
    {
        var savedFavorites = _settingsService.Load().RadioFavoriteStations ?? new List<string>();
        _radioStations.AddRange(new[]
        {
            new RadioStation("Радио Ваня", "Поп / хиты", "https://icecast-radiovanya.cdnvideo.ru/radiovanya"),
            new RadioStation("Русское Радио", "Русская музыка", "https://rusradio.hostingradio.ru/rusradio96.aacp"),
            new RadioStation("DFM Дискач 90-х", "Танцевальные хиты 90-х", "https://dfm-disc90.hostingradio.ru/disc9096.aacp"),
            new RadioStation("Anon.FM", "Электронная музыка", "https://icecast.anon.fm/radio"),
            new RadioStation("DFM Russian Dance", "Dance / EDM", "https://dfm-dfmrusdance.hostingradio.ru/dfmrusdance96.aacp")
        });
        foreach (var station in _radioStations)
            station.IsFavorite = savedFavorites.Contains(station.Name, StringComparer.OrdinalIgnoreCase);
        RefreshRadioStations();
    }

    private static string RadioCatalogCachePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CurPlay", "radio-catalog.json");

    private void LoadCachedRadioCatalog()
    {
        try
        {
            var path = RadioCatalogCachePath;
            if (!File.Exists(path)) return;
            var cached = JsonSerializer.Deserialize<List<RadioCacheEntry>>(File.ReadAllText(path));
            if (cached is null || cached.Count == 0) return;

            var favorites = _settingsService.Load().RadioFavoriteStations ?? [];
            var stations = cached
                .Where(item => !string.IsNullOrWhiteSpace(item.Name)
                    && !string.IsNullOrWhiteSpace(item.StreamUrl)
                    && Uri.TryCreate(item.StreamUrl, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                .Select(item =>
                {
                    var station = new RadioStation(item.Name.Trim(), item.Genre ?? "Радио", item.StreamUrl.Trim());
                    station.IsFavorite = favorites.Contains(station.Name, StringComparer.OrdinalIgnoreCase);
                    return station;
                })
                .ToList();

            if (stations.Count == 0) return;
            _radioStations.Clear();
            _radioStations.AddRange(stations);
            RefreshRadioStations();
            RadioStatusText.Text = $"Загружен сохранённый каталог: {stations.Count} станций. Обновляем список...";
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Radio catalog cache read failed: " + ex);
        }
    }

    private async Task LoadRadioCatalogAsync()
    {
        if (_radioCatalogLoaded) return;
        _radioCatalogLoaded = true;

        // Show the last successful large catalog immediately, even when the API is offline.
        LoadCachedRadioCatalog();
        if (_radioStations.Count <= 5)
            RadioStatusText.Text = "Загружаем расширенный каталог радиостанций...";

        var apiHosts = new[]
        {
            "https://all.api.radio-browser.info",
            "https://de1.api.radio-browser.info",
            "https://nl1.api.radio-browser.info",
            "https://at1.api.radio-browser.info",
            "https://us1.api.radio-browser.info"
        };
        var queries = new[]
        {
            "/json/stations/search?language=russian&limit=1000&order=clickcount&reverse=true&hidebroken=true",
            "/json/stations/search?countrycode=RU&limit=1000&order=clickcount&reverse=true&hidebroken=true"
        };

        var requests = (from host in apiHosts
                        from query in queries
                        select FetchRadioBatchAsync(host + query)).ToArray();
        var batches = await Task.WhenAll(requests);
        var allStations = batches.SelectMany(batch => batch).ToList();

        var favorites = _settingsService.Load().RadioFavoriteStations ?? [];
        var loaded = allStations
            .Where(item => !string.IsNullOrWhiteSpace(item.Name)
                && !string.IsNullOrWhiteSpace(item.UrlResolved)
                && Uri.TryCreate(item.UrlResolved, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .GroupBy(item => item.UrlResolved!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(item => item.ClickCount)
            .Select(item =>
            {
                var tags = string.Join(" • ", (item.Tags ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Take(3));
                var genre = string.IsNullOrWhiteSpace(tags) ? "Русскоязычное радио" : tags;
                var station = new RadioStation(item.Name!.Trim(), genre, item.UrlResolved!.Trim());
                station.IsFavorite = favorites.Contains(station.Name, StringComparer.OrdinalIgnoreCase);
                return station;
            })
            .ToList();

        if (loaded.Count > 0)
        {
            _radioStations.Clear();
            _radioStations.AddRange(loaded);
            RefreshRadioStations();
            try
            {
                var directory = Path.GetDirectoryName(RadioCatalogCachePath)!;
                Directory.CreateDirectory(directory);
                var cache = loaded.Select(item => new RadioCacheEntry
                {
                    Name = item.Name,
                    Genre = item.Genre,
                    StreamUrl = item.StreamUrl
                }).ToList();
                await File.WriteAllTextAsync(RadioCatalogCachePath, JsonSerializer.Serialize(cache));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Radio catalog cache write failed: " + ex);
            }
            RadioStatusText.Text = $"Каталог загружен: {loaded.Count} радиостанций. Список сохранён на этом компьютере.";
        }
        else
        {
            _radioCatalogLoaded = false;
            RadioStatusText.Text = _radioStations.Count > 5
                ? $"Серверы каталога временно недоступны. Оставлен сохранённый список: {_radioStations.Count} станций."
                : "Не удалось получить расширенный каталог. Пока доступен резервный список из 5 станций.";
        }
    }

    private static async Task<List<RadioBrowserStation>> FetchRadioBatchAsync(string url)
    {
        try
        {
            using var response = await RadioHttpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync();
            return await JsonSerializer.DeserializeAsync<List<RadioBrowserStation>>(stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Radio Browser query failed (" + url + "): " + ex.Message);
            return [];
        }
    }

    private async void RadioCatalogRefresh_Click(object sender, RoutedEventArgs e)
    {
        _radioCatalogLoaded = false;
        await LoadRadioCatalogAsync();
    }

    private sealed class RadioCacheEntry
    {
        public string Name { get; set; } = string.Empty;
        public string Genre { get; set; } = string.Empty;
        public string StreamUrl { get; set; } = string.Empty;
    }

    private sealed class RadioBrowserStation
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("tags")] public string? Tags { get; set; }
        [JsonPropertyName("url_resolved")] public string? UrlResolved { get; set; }
        [JsonPropertyName("clickcount")] public long ClickCount { get; set; }
    }

    private void RefreshRadioStations()
    {
        if (RadioStationsList is null) return;
        var search = RadioSearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = _radioStations.Where(station =>
            (!_showRadioFavorites || station.IsFavorite)
            && (string.IsNullOrWhiteSpace(search)
                || station.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || station.Genre.Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();
        RadioStationsList.ItemsSource = filtered;
        RadioFavoritesButton.Content = _showRadioFavorites ? "★  Показать все станции" : "☆  Только избранное";
    }

    private void RadioSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshRadioStations();

    private void RadioFavorites_Click(object sender, RoutedEventArgs e)
    {
        _showRadioFavorites = !_showRadioFavorites;
        RefreshRadioStations();
    }

    private void RadioFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (RadioStationsList.SelectedItem is not RadioStation station)
        {
            RadioStatusText.Text = "Сначала выбери станцию.";
            return;
        }
        station.IsFavorite = !station.IsFavorite;
        var settings = _settingsService.Load();
        settings.RadioFavoriteStations = _radioStations.Where(item => item.IsFavorite).Select(item => item.Name).ToList();
        _settingsService.Save(settings);
        RefreshRadioStations();
        RadioStationsList.SelectedItem = station;
        RadioStatusText.Text = station.IsFavorite ? "Станция добавлена в избранное." : "Станция удалена из избранного.";
    }

    private void RadioStationsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RadioStationsList.SelectedItem is RadioStation station)
        {
            RadioNowPlayingText.Text = station.Name;
            RadioGenreText.Text = station.Genre;
        }
    }

    private void RadioPlay_Click(object sender, RoutedEventArgs e)
    {
        if (RadioStationsList.SelectedItem is not RadioStation station)
        {
            RadioStatusText.Text = "Сначала выбери станцию в списке.";
            return;
        }
        try
        {
            if (_radioLibVlc is null || _radioMediaPlayer is null)
            {
                RadioStatusText.Text = "Аудиодвижок VLC недоступен. Открой crash.log для диагностики.";
                return;
            }
            _radioMediaPlayer.Stop();
            using var media = new Media(_radioLibVlc, station.StreamUrl, FromType.FromLocation);
            if (!_radioMediaPlayer.Play(media))
                throw new InvalidOperationException("VLC не смог открыть этот поток.");
            RadioNowPlayingText.Text = station.Name;
            RadioGenreText.Text = station.Genre;
            RadioStatusText.Text = "Подключаемся к эфиру...";
        }
        catch (Exception ex) { RadioStatusText.Text = "Не удалось запустить поток: " + ex.Message; }
    }

    private void RadioStop_Click(object sender, RoutedEventArgs e)
    {
        _radioMediaPlayer?.Stop();
        RadioStatusText.Text = "Воспроизведение остановлено.";
    }

    private void VkMusicSearch_Click(object sender, RoutedEventArgs e)
    {
        VkMusicStatusText.Text = "VK Музыка пока не подключена. Для реального каталога нужен официальный доступ VK ID и разрешённые VK методы; CurPlay пока не имеет идентификатора приложения и токена.";
        MessageBox.Show("Подключение VK Музыки ещё не настроено. CurPlay не должен запрашивать пароль VK напрямую. Для интеграции требуется зарегистрированное приложение VK ID, его Client ID и разрешённый доступ к нужным методам API. Сейчас этих данных в проекте нет, поэтому поиск и воспроизведение пока не активны.", "CurPlay — подключение VK Музыки", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void VkVideoSearch_Click(object sender, RoutedEventArgs e)
    {
        VkVideoStatusText.Text = "VK Видео пока не подключено. Нужна официальная авторизация VK ID и доступ к API видео.";
        MessageBox.Show("Подключение VK Видео ещё не настроено. Для поиска и получения списка видео требуется Client ID приложения VK ID и авторизация с разрешёнными правами API. Сейчас эти данные не заданы, поэтому кнопка показывает инструкцию, а не запускает фиктивный поиск.", "CurPlay — подключение VK Видео", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private sealed class RadioStation
    {
        public string Name { get; }
        public string Genre { get; }
        public string StreamUrl { get; }
        public bool IsFavorite { get; set; }
        public string FavoriteMark => IsFavorite ? "★" : string.Empty;
        public RadioStation(string name, string genre, string streamUrl)
        {
            Name = name;
            Genre = genre;
            StreamUrl = streamUrl;
        }
    }

    private void LoadAppearanceAndMusic()
    {
        var settings = _settingsService.Load();
        ApplyTheme(settings.Theme);
        ApplyRadioSkin(settings.RadioSkin);
        if (settings.FullscreenMode)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Normal;
        }
        _musicFiles.Clear();
        _musicFiles.AddRange(settings.MusicFiles.Where(File.Exists));
        RefreshPlaylist();
    }

    private void ApplyTheme(string theme)
    {
        var palette = theme switch
        {
            "Carbon" => new[] { "#101317", "#171C22", "#222A33", "#52B8D5", "#9BAAB8", "#F2F5F7" },
            "Light" => new[] { "#E8EEF3", "#DCE5EC", "#FFFFFF", "#168A70", "#526779", "#17232D" },
            _ => new[] { "#0D1520", "#131F2D", "#1B2B3C", "#55C7A5", "#8FA4B8", "#F2F5F7" }
        };
        SetBrush("BackgroundBrush", palette[0]);
        SetBrush("SidebarBrush", palette[1]);
        SetBrush("PanelBrush", palette[2]);
        SetBrush("AccentBrush", palette[3]);
        SetBrush("MutedBrush", palette[4]);
        SetBrush("TextBrush", palette[5]);
    }

    private void ApplyRadioSkin(string skin)
    {
        var palette = skin switch
        {
            "Classic" => new[] { "#111315", "#202326", "#303438", "#E6A84A", "#A9A39A", "#F5F0E7" },
            "Minimal" => new[] { "#05090D", "#0A1118", "#101B24", "#66D9C5", "#78909C", "#E8F1F5" },
            _ => new[] { "#090F18", "#0D1723", "#142333", "#58D6B4", "#91A5B8", "#F2F5F7" }
        };

        // Local page resources make the selected head-unit skin independent
        // from the overall CurPlay desktop theme.
        SetPageBrush("BackgroundBrush", palette[0]);
        SetPageBrush("SidebarBrush", palette[1]);
        SetPageBrush("PanelBrush", palette[2]);
        SetPageBrush("AccentBrush", palette[3]);
        SetPageBrush("MutedBrush", palette[4]);
        SetPageBrush("TextBrush", palette[5]);
        RadioPage.Background = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(palette[0])!);

        RadioNowPlayingText.FontSize = skin == "Minimal" ? 22 : skin == "Classic" ? 25 : 27;
        RadioNowPlayingText.FontFamily = new System.Windows.Media.FontFamily(
            skin == "Classic" ? "Consolas" : "Segoe UI");
        RadioGenreText.FontFamily = RadioNowPlayingText.FontFamily;
    }

    private void SetPageBrush(string key, string color)
    {
        if (System.Windows.Media.ColorConverter.ConvertFromString(color) is System.Windows.Media.Color parsed)
            RadioPage.Resources[key] = new System.Windows.Media.SolidColorBrush(parsed);
    }

    private void SetBrush(string key, string color)
    {
        if (System.Windows.Media.ColorConverter.ConvertFromString(color) is System.Windows.Media.Color parsed)
        {
            // Store the themed brush in this window's writable resource dictionary.
            // DynamicResource references resolve this local value before the application-level default.
            Resources[key] = new System.Windows.Media.SolidColorBrush(parsed);
        }
    }

    private static MusicTrack ReadTrackMetadata(string path)
    {
        var track = new MusicTrack
        {
            Path = path,
            Title = System.IO.Path.GetFileNameWithoutExtension(path),
            Artist = string.Empty,
            DisplayName = System.IO.Path.GetFileNameWithoutExtension(path)
        };

        try
        {
            using var file = TagFile.Create(path);
            if (!string.IsNullOrWhiteSpace(file.Tag.Title))
                track.Title = file.Tag.Title.Trim();

            track.Artist = file.Tag.FirstPerformer ?? string.Empty;
            if (string.IsNullOrWhiteSpace(track.Artist))
                track.Artist = file.Tag.AlbumArtists.FirstOrDefault() ?? string.Empty;

            if (file.Tag.Pictures.Length > 0)
                track.CoverData = file.Tag.Pictures[0].Data.Data;

            track.DisplayName = string.IsNullOrWhiteSpace(track.Artist)
                ? track.Title
                : $"{track.Title} — {track.Artist}";
        }
        catch
        {
            // If tags are missing or unreadable, use the filename as the title.
        }

        return track;
    }

    private void ShowArtwork(byte[]? coverData)
    {
        AlbumArtwork.Source = null;
        AlbumArtwork.Visibility = Visibility.Collapsed;
        AlbumArtworkPlaceholder.Visibility = Visibility.Visible;

        if (coverData is not { Length: > 0 })
            return;

        try
        {
            using var stream = new MemoryStream(coverData);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            AlbumArtwork.Source = image;
            AlbumArtworkPlaceholder.Visibility = Visibility.Collapsed;
            AlbumArtwork.Visibility = Visibility.Visible;
        }
        catch
        {
            // Keep the music-note placeholder if the embedded image is invalid.
        }
    }

    private void AddMusic_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Добавить музыку",
            Filter = "Аудиофайлы|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|Все файлы|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var file in dialog.FileNames)
            if (!_musicFiles.Contains(file, StringComparer.OrdinalIgnoreCase))
                _musicFiles.Add(file);
        SaveMusicFiles();
        RefreshPlaylist();
        if (_currentTrackIndex < 0 && _musicFiles.Count > 0)
            SelectTrack(0, false);
    }

    private void ClearPlaylist_Click(object sender, RoutedEventArgs e)
    {
        AudioPlayer.Stop();
        _playbackTimer.Stop();
        PlaybackProgress.Value = 0;
        PlaybackPositionText.Text = "00:00";
        PlaybackDurationText.Text = "00:00";
        _musicFiles.Clear();
        _currentTrackIndex = -1;
        SaveMusicFiles();
        RefreshPlaylist();
        NowPlayingTitle.Text = "Ничего не воспроизводится";
        NowPlayingSubtitle.Text = "Добавь аудиофайлы в плейлист";
        AlbumArtwork.Source = null;
        AlbumArtwork.Visibility = Visibility.Collapsed;
        AlbumArtworkPlaceholder.Visibility = Visibility.Visible;
        PlayPauseButton.Content = "▶";
    }

    private void RefreshPlaylist()
    {
        if (MusicPlaylist is null) return;
        _musicTracks.Clear();
        _musicTracks.AddRange(_musicFiles.Select(ReadTrackMetadata));
        MusicPlaylist.ItemsSource = null;
        MusicPlaylist.ItemsSource = _musicTracks;
        if (_currentTrackIndex >= _musicFiles.Count) _currentTrackIndex = -1;
    }

    private void SaveMusicFiles()
    {
        var settings = _settingsService.Load();
        settings.MusicFiles = [.. _musicFiles];
        _settingsService.Save(settings);
    }

    private void MusicPlaylist_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MusicPlaylist.SelectedIndex >= 0)
            SelectTrack(MusicPlaylist.SelectedIndex, true);
    }

    private void SelectTrack(int index, bool play)
    {
        if (index < 0 || index >= _musicFiles.Count) return;
        _currentTrackIndex = index;
        MusicPlaylist.SelectedIndex = index;
        AudioPlayer.Stop();
        AudioPlayer.Source = new Uri(_musicFiles[index]);
        PlaybackProgress.Value = 0;
        PlaybackPositionText.Text = "00:00";
        PlaybackDurationText.Text = "00:00";
        var track = index < _musicTracks.Count ? _musicTracks[index] : ReadTrackMetadata(_musicFiles[index]);
        NowPlayingTitle.Text = track.Title;
        NowPlayingSubtitle.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Локальный файл" : track.Artist;
        ShowArtwork(track.CoverData);
        if (play)
        {
            AudioPlayer.Play();
            PlayPauseButton.Content = "Ⅱ";
        }
        else PlayPauseButton.Content = "▶";
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_musicFiles.Count == 0) { AddMusic_Click(sender, e); return; }
        if (_currentTrackIndex < 0) { SelectTrack(0, true); return; }
        if (AudioPlayer.Source is null) { SelectTrack(_currentTrackIndex, true); return; }
        if (PlayPauseButton.Content?.ToString() == "Ⅱ")
        {
            AudioPlayer.Pause();
            PlayPauseButton.Content = "▶";
        }
        else
        {
            AudioPlayer.Play();
            PlayPauseButton.Content = "Ⅱ";
        }
    }

    private void PreviousTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_musicFiles.Count > 0)
            SelectTrack((_currentTrackIndex - 1 + _musicFiles.Count) % _musicFiles.Count, true);
    }

    private void NextTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_musicFiles.Count > 0)
            SelectTrack((_currentTrackIndex + 1) % _musicFiles.Count, true);
    }

    private void AudioPlayer_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (AudioPlayer.NaturalDuration.HasTimeSpan)
        {
            var duration = AudioPlayer.NaturalDuration.TimeSpan;
            PlaybackProgress.Maximum = Math.Max(1, duration.TotalSeconds);
            PlaybackDurationText.Text = FormatTime(duration);
            _playbackTimer.Start();
        }
    }

    private void UpdatePlaybackProgress()
    {
        if (!AudioPlayer.NaturalDuration.HasTimeSpan || AudioPlayer.Source is null)
            return;

        _updatingPlaybackProgress = true;
        PlaybackProgress.Value = Math.Clamp(AudioPlayer.Position.TotalSeconds, 0, PlaybackProgress.Maximum);
        PlaybackPositionText.Text = FormatTime(AudioPlayer.Position);
        _updatingPlaybackProgress = false;
    }

    private void PlaybackProgress_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingPlaybackProgress || AudioPlayer.Source is null)
            return;

        try
        {
            AudioPlayer.Position = TimeSpan.FromSeconds(PlaybackProgress.Value);
            PlaybackPositionText.Text = FormatTime(AudioPlayer.Position);
        }
        catch (InvalidOperationException)
        {
            // Media duration may not be available until MediaOpened.
        }
    }

    private static string FormatTime(TimeSpan value) =>
        value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"mm\:ss");

    private void AudioPlayer_MediaEnded(object sender, RoutedEventArgs e) => NextTrack_Click(sender, e);

    private void AudioPlayer_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _playbackTimer.Stop();
        NowPlayingSubtitle.Text = "Не удалось открыть этот аудиофайл.";
        PlayPauseButton.Content = "▶";
    }

    private sealed class MusicTrack
    {
        public string Path { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public byte[]? CoverData { get; set; }
    }

    private void OpenSettings()
    {
        var settingsWindow = new SettingsWindow { Owner = this };
        if (settingsWindow.ShowDialog() == true)
        {
            LoadAppearanceAndMusic();
            _truckScreenWindow?.RefreshSkin();
            RefreshGameStatus();
        }
    }

    private void GameSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void RefreshGameStatus()
    {
        var settings = _settingsService.Load();
        var gamePath = settings.Ets2InstallPath;
        var isRunning = Process.GetProcessesByName("eurotrucks2").Length > 0;

        if (isRunning)
        {
            GameStatusText.Text = "Игра запущена";
            GameStatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
            GamePathStatusText.Text = "CurPlay обнаружил работающий Euro Truck Simulator 2.";
            LaunchGameButton.Content = "Игра запущена";
            LaunchGameButton.IsEnabled = false;
            return;
        }

        LaunchGameButton.Content = "Запустить ETS2";
        LaunchGameButton.IsEnabled = true;

        if (SettingsService.IsValidEts2Directory(gamePath, out var message))
        {
            GameStatusText.Text = "Игра установлена";
            GameStatusText.Foreground = System.Windows.Media.Brushes.White;
            GamePathStatusText.Text = message;
        }
        else
        {
            GameStatusText.Text = "Путь к игре не настроен";
            GameStatusText.Foreground = System.Windows.Media.Brushes.Orange;
            GamePathStatusText.Text = "Открой настройки и укажи корневую папку ETS2.";
        }
    }

    private void RefreshTelemetry()
    {
        var gamePath = _settingsService.Load().Ets2InstallPath;
        var pluginPath = Ets2TelemetryService.FindPluginPath(gamePath);

        if (pluginPath is null)
        {
            TelemetryConnectionText.Text = "ТЕЛЕМЕТРИЯ НЕ УСТАНОВЛЕНА";
            TelemetrySpeedText.Text = "—";
            TelemetryRpmText.Text = "—";
            TelemetryGearText.Text = "—";
            TelemetryFuelText.Text = "—";
            TelemetryRouteText.Text = "Нажми «Установить телеметрию» — CurPlay сам добавит плагин в папку ETS2.";
            return;
        }

        if (!_telemetryService.TryRead(out var data) || data is null)
        {
            TelemetryConnectionText.Text = "ПЛАГИН НАЙДЕН • ОЖИДАНИЕ ДАННЫХ";
            TelemetrySpeedText.Text = "—";
            TelemetryRpmText.Text = "—";
            TelemetryGearText.Text = "—";
            TelemetryFuelText.Text = "—";
            TelemetryRouteText.Text = "Плагин установлен. Запусти ETS2 или загрузи профиль, чтобы появились данные.";
            return;
        }

        TelemetryConnectionText.Text = data.IsPaused ? "ИГРА НА ПАУЗЕ" : "ТЕЛЕМЕТРИЯ ПОДКЛЮЧЕНА";
        TelemetrySpeedText.Text = $"{Math.Max(0, data.SpeedKmh):0}";
        TelemetryRpmText.Text = $"{Math.Max(0, data.Rpm):0}";
        TelemetryGearText.Text = data.Gear switch
        {
            -1 => "R",
            0 => "N",
            > 0 => data.Gear.ToString(),
            _ => "—"
        };
        TelemetryFuelText.Text = $"{Math.Max(0, data.FuelLitres):0} л";
        TelemetryRouteText.Text = data.NavigationDistanceKm > 0
            ? $"До точки навигации: {data.NavigationDistanceKm:0.0} км  •  Лимит: {data.SpeedLimitKmh:0} км/ч"
            : $"Координаты игры: X {data.PositionX:0}, Z {data.PositionZ:0}";
    }

    private async void InstallTelemetry_Click(object sender, RoutedEventArgs e)
    {
        var gamePath = _settingsService.Load().Ets2InstallPath;
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            MessageBox.Show("Сначала укажи корневую папку Euro Truck Simulator 2 в настройках CurPlay.",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Information);
            OpenSettings();
            return;
        }

        var button = sender as Button;
        if (button is not null)
        {
            button.IsEnabled = false;
            button.Content = "УСТАНОВКА...";
        }

        try
        {
            var result = await _telemetryInstaller.InstallAsync(gamePath);
            MessageBox.Show(result.Message, "CurPlay — телеметрия",
                MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            RefreshTelemetry();
            if (result.Success) EnsureTruckScreenPublisher();
        }
        finally
        {
            if (button is not null)
            {
                button.IsEnabled = true;
                button.Content = "УСТАНОВИТЬ ТЕЛЕМЕТРИЮ";
            }
        }
    }

    private async void InstallScreenMod_Click(object sender, RoutedEventArgs e)
    {
        var gamePath = _settingsService.Load().Ets2InstallPath;
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            MessageBox.Show("Сначала укажи корневую папку Euro Truck Simulator 2 в настройках CurPlay.",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Information);
            OpenSettings();
            return;
        }

        var button = sender as Button;
        if (button is not null)
        {
            button.IsEnabled = false;
            button.Content = "СОЗДАНИЕ МОДА...";
        }

        try
        {
            var result = await _screenModInstaller.InstallAsync(gamePath);
            MessageBox.Show(result.Message, "CurPlay — экран грузовика",
                MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (result.Success) EnsureTruckScreenPublisher();
        }
        finally
        {
            if (button is not null)
            {
                button.IsEnabled = true;
                button.Content = "УСТАНОВИТЬ МОД ЭКРАНА";
            }
        }
    }

    private void LaunchGame_Click(object sender, RoutedEventArgs e)
    {
        var gamePath = _settingsService.Load().Ets2InstallPath;
        if (!SettingsService.IsValidEts2Directory(gamePath, out var message))
        {
            MessageBox.Show(message + Environment.NewLine + "Сначала укажи папку игры в настройках.",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning);
            OpenSettings();
            return;
        }

        var executable = Path.Combine(gamePath, "bin", "win_x64", "eurotrucks2.exe");
        if (!File.Exists(executable))
            executable = Path.Combine(gamePath, "bin", "win_x86", "eurotrucks2.exe");

        if (!File.Exists(executable))
        {
            MessageBox.Show("Не найден файл eurotrucks2.exe в папке bin.",
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = true
            });
            GameStatusText.Text = "Запускаем игру...";
            LaunchGameButton.IsEnabled = false;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось запустить ETS2: " + ex.Message,
                "CurPlay", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}