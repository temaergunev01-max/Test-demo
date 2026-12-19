using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CurPlay.Services;
using Microsoft.Web.WebView2.Core;

namespace CurPlay;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly DispatcherTimer _gameStatusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _browserInitialized;

    public MainWindow()
    {
        InitializeComponent();
        _gameStatusTimer.Tick += (_, _) => RefreshGameStatus();
        Loaded += (_, _) => RefreshGameStatus();
        Closed += (_, _) => _gameStatusTimer.Stop();
        _gameStatusTimer.Start();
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
        if (page == "Настройки")
        {
            OpenSettings();
            return;
        }

        PageTitle.Text = page == "Главная" ? "Добро пожаловать в CurPlay" : page;
        PageSubtitle.Text = page switch
        {
            "Главная" => "Мультимедиа-панель для твоего грузовика",
            "Карты" => "Яндекс Карты — навигация и маршруты",
            "Музыка" => "Яндекс Музыка — онлайн-воспроизведение",
            "Радио" => "Онлайн-радиостанции",
            "VK Видео" => "VK Видео — ролики и трансляции",
            "Браузер" => "Интернет-браузер CurPlay",
            "Погода" => "Прогноз погоды",
            _ => "Мультимедиа-панель CurPlay"
        };

        if (page == "Главная")
        {
            BrowserPage.Visibility = Visibility.Collapsed;
            HomePage.Visibility = Visibility.Visible;
            return;
        }

        HomePage.Visibility = Visibility.Collapsed;
        BrowserPage.Visibility = Visibility.Visible;
        _ = NavigateToPageAsync(page);
    }

    private static string GetPageUrl(string page) => page switch
    {
        "Карты" => "https://yandex.ru/maps",
        "Музыка" => "https://music.yandex.ru",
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

    private void OpenSettings()
    {
        var settingsWindow = new SettingsWindow { Owner = this };
        if (settingsWindow.ShowDialog() == true)
            RefreshGameStatus();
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