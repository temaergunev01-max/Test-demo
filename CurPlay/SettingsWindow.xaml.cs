using Microsoft.Win32;
using System.Windows;
using CurPlay.Models;
using CurPlay.Services;

namespace CurPlay;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService = new();

    public SettingsWindow()
    {
        InitializeComponent();
        GamePathTextBox.Text = _settingsService.Load().Ets2InstallPath;
        ValidateCurrentPath();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выбери папку Euro Truck Simulator 2",
            Multiselect = false
        };

        if (!string.IsNullOrWhiteSpace(GamePathTextBox.Text)
            && System.IO.Directory.Exists(GamePathTextBox.Text))
        {
            dialog.InitialDirectory = GamePathTextBox.Text;
        }

        if (dialog.ShowDialog(this) == true)
        {
            GamePathTextBox.Text = dialog.FolderName;
            ValidateCurrentPath();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var path = GamePathTextBox.Text.Trim();
        if (!SettingsService.IsValidEts2Directory(path, out var message))
        {
            StatusText.Text = message;
            StatusText.Foreground = System.Windows.Media.Brushes.Orange;
            return;
        }

        try
        {
            _settingsService.Save(new AppSettings { Ets2InstallPath = path });
            StatusText.Text = "Путь сохранён. " + message;
            StatusText.Foreground = System.Windows.Media.Brushes.LightGreen;
            MessageBox.Show("Путь к ETS2 сохранён.", "CurPlay",
                MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить настройки: " + ex.Message;
            StatusText.Foreground = System.Windows.Media.Brushes.Orange;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ValidateCurrentPath()
    {
        if (string.IsNullOrWhiteSpace(GamePathTextBox.Text))
        {
            StatusText.Text = "Путь ещё не настроен.";
            return;
        }

        var valid = SettingsService.IsValidEts2Directory(GamePathTextBox.Text, out var message);
        StatusText.Text = message;
        StatusText.Foreground = valid
            ? System.Windows.Media.Brushes.LightGreen
            : System.Windows.Media.Brushes.Orange;
    }
}
