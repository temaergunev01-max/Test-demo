using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CurPlay.Services;

namespace CurPlay;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly DispatcherTimer _gameStatusTimer = new() { Interval = TimeSpan.FromSeconds(2) };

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
        if (sender is Button button && button.Tag is string page) ShowPage(page);
    }

    private void AppTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string page) ShowPage(page);
    }

    private void ShowPage(string page)
    {
        if (page == "Настройки")
        {
            OpenSettings();
            return;
        }

        PageTitle.Text = page;
        PageSubtitle.Text = page switch
        {
            "Главная" => "Мультимедиа-панель для твоего грузовика",
            "Карты" => "Навигация и маршрут — модуль в разработке",
            "Музыка" => "Яндекс Музыка и VK Музыка — модуль в разработке",
            "Радио" => "Онлайн-радиостанции — модуль в разработке",
            "VK Видео" => "Видео-сервис VK — модуль в разработке",
            "Браузер" => "Встроенный браузер — модуль в разработке",
            "Погода" => "Погода по маршруту — модуль в разработке",
            _ => "Мультимедиа-панель CurPlay"
        };
        if (page == "Браузер") OpenExternal("https://ya.ru");
        else if (page == "VK Видео") OpenExternal("https://vkvideo.ru");
        else if (page == "Музыка") OpenExternal("https://music.yandex.ru");
        else if (page == "Карты") OpenExternal("https://yandex.ru/maps");
        else if (page == "Радио") OpenExternal("https://top-radio.ru");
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

    private static void OpenExternal(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show($"Не удалось открыть ссылку: {ex.Message}", "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}