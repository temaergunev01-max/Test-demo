using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
namespace CurPlay;
public partial class MainWindow : Window
{
    public MainWindow() { InitializeComponent(); }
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
            var settingsWindow = new SettingsWindow { Owner = this };
            settingsWindow.ShowDialog();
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
            "Настройки" => "Настройка CurPlay и расположения ETS2",
            _ => "Мультимедиа-панель CurPlay"
        };
        if (page == "Браузер") OpenExternal("https://ya.ru");
        else if (page == "VK Видео") OpenExternal("https://vkvideo.ru");
        else if (page == "Музыка") OpenExternal("https://music.yandex.ru");
        else if (page == "Карты") OpenExternal("https://yandex.ru/maps");
        else if (page == "Радио") OpenExternal("https://top-radio.ru");
    }
    private static void OpenExternal(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show($"Не удалось открыть ссылку: {ex.Message}", "CurPlay", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}