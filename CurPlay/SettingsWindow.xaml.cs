using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using CurPlay.Models;
using CurPlay.Services;

namespace CurPlay;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService = new();

    public SettingsWindow()
    {
        InitializeComponent();
        var settings = _settingsService.Load();
        GamePathTextBox.Text = settings.Ets2InstallPath;
        FullscreenCheckBox.IsChecked = settings.FullscreenMode;
        foreach (ComboBoxItem item in RadioSkinComboBox.Items)
            if (string.Equals(item.Tag?.ToString(), settings.RadioSkin, StringComparison.OrdinalIgnoreCase))
                RadioSkinComboBox.SelectedItem = item;
        RadioSkinComboBox.SelectionChanged += (_, _) => UpdateRadioSkinPreview();
        UpdateRadioSkinPreview();
        foreach (ComboBoxItem item in ThemeComboBox.Items)
            if (string.Equals(item.Tag?.ToString(), settings.Theme, StringComparison.OrdinalIgnoreCase))
                ThemeComboBox.SelectedItem = item;
        ValidateCurrentPath();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выбери папку Euro Truck Simulator 2", Multiselect = false };
        if (System.IO.Directory.Exists(GamePathTextBox.Text))
            dialog.InitialDirectory = GamePathTextBox.Text;
        if (dialog.ShowDialog(this) == true)
        {
            GamePathTextBox.Text = dialog.FolderName;
            ValidateCurrentPath();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var path = GamePathTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(path) && !SettingsService.IsValidEts2Directory(path, out var error))
        {
            StatusText.Text = error;
            StatusText.Foreground = System.Windows.Media.Brushes.Orange;
            return;
        }

        try
        {
            var old = _settingsService.Load();
            var theme = (ThemeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "WestPlayDark";
            _settingsService.Save(new AppSettings
            {
                Ets2InstallPath = path,
                MusiMuXPath = old.MusiMuXPath,
                Theme = theme,
                RadioSkin = (RadioSkinComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Modern",
                RadioFavoriteStations = old.RadioFavoriteStations,
                FullscreenMode = FullscreenCheckBox.IsChecked == true,
                MusicFiles = old.MusicFiles
            });
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось сохранить настройки: " + ex.Message;
            StatusText.Foreground = System.Windows.Media.Brushes.Orange;
        }
    }

    private void UpdateRadioSkinPreview()
    {
        var skin = (RadioSkinComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Modern";
        (RadioSkinPreviewTitle.Text, RadioSkinPreviewSubtitle.Text) = skin switch
        {
            "Classic" => ("CURPLAY  •  FM 101.2", "◀◀   RADIO   ▶▶   ·   98.5 MHz"),
            "Minimal" => ("CURPLAY", "PLAY  /  PAUSE  /  NEXT"),
            _ => ("CURPLAY  /  MEDIA", "♫  Музыка · Радио · Навигация")
        };
    }

    private void PreviewTruckScreen_Click(object sender, RoutedEventArgs e)
    {
        var screen = new TruckScreenWindow { Owner = this };
        screen.Show();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ValidateCurrentPath()
    {
        if (string.IsNullOrWhiteSpace(GamePathTextBox.Text))
        {
            StatusText.Text = "Путь к ETS2 пока не настроен.";
            StatusText.Foreground = System.Windows.Media.Brushes.Gray;
            return;
        }
        var valid = SettingsService.IsValidEts2Directory(GamePathTextBox.Text, out var message);
        StatusText.Text = message;
        StatusText.Foreground = valid ? System.Windows.Media.Brushes.LightGreen : System.Windows.Media.Brushes.Orange;
    }
}