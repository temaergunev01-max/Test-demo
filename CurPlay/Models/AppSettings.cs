namespace CurPlay.Models;

public sealed class AppSettings
{
    public string Ets2InstallPath { get; set; } = string.Empty;
    public string MusiMuXPath { get; set; } = string.Empty;
    public string Theme { get; set; } = "WestPlayDark";
    public string RadioSkin { get; set; } = "Modern";
    public bool FullscreenMode { get; set; }
    public List<string> MusicFiles { get; set; } = [];
    public List<string> RadioFavoriteStations { get; set; } = [];
}