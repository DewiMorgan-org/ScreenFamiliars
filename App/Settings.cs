using System.Text.Json;
namespace ScreenFamiliars;

sealed record Placement(string Key, string Model, string Clip, double X, double Y, double Scale, double Speed, bool Flip = false, bool Locked = false, bool Through = false, bool Top = true, bool Paused = false);

sealed class Settings
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenFamiliars");
    public static string PathFor(bool unrestricted) => Path.Combine(Home, unrestricted ? "testing.json" : "settings.json");
    public Dictionary<string, string> Folders { get; set; } = [];
    public Dictionary<string, string> Profiles { get; set; } = [];
    public Dictionary<string, List<Placement>> Groups { get; set; } = [];
    public HashSet<string> Favorites { get; set; } = [];
    public List<Placement> Last { get; set; } = [];
    public bool Restore { get; set; } = true;
    public bool HideFullscreen { get; set; }
    public bool Snap { get; set; } = true;
    public bool SaveLayout { get; set; } = true;
    public bool ControlBar { get; set; }
    public int RotateMinutes { get; set; }
    public double Speed { get; set; } = 1;
    public double Scale { get; set; } = 1;
    public static Settings Read(bool unrestricted)
    {
        try
        {
            if (File.Exists(PathFor(unrestricted)))
            {
                var o = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathFor(unrestricted)));
                if (o is { Folders: not null, Profiles: not null, Groups: not null, Favorites: not null, Last: not null } && o.Scale is >= .2 and <= 3 && o.Speed is >= .1 and <= 4) return o;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }
    public void Write(bool unrestricted)
    {
        Directory.CreateDirectory(Home);
        string dest = PathFor(unrestricted);
        File.WriteAllText(dest + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(dest + ".tmp", dest, true);
    }
}
