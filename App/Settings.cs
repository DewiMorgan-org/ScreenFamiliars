using System.Text.Json;
namespace ScreenFamiliars;

sealed record Placement(string Key, string Model, string Clip, double X, double Y, double Scale, double Speed,
    bool Flip = false, bool Locked = false, bool Through = false, bool Top = true, bool Paused = false,
    Guid DesktopId = default, double Playhead = 0, bool? NativeRender = null);

sealed class Settings
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenFamiliars");
    public Dictionary<string, Placement> Remembered { get; set; } = [];
    public Dictionary<string, bool> RenderChoices { get; set; } = [];
    public bool Paused { get; set; }
    public Dictionary<string, string> Folders { get; set; } = [];
    public Dictionary<string, string> Profiles { get; set; } = [];
    public Dictionary<string, List<Placement>> Groups { get; set; } = [];
    public HashSet<string> Favorites { get; set; } = [];
    public List<Placement> Last { get; set; } = [];
    public bool Restore { get; set; } = true;
    public bool HideFullscreen { get; set; }
    public bool LimitToMonitor { get; set; }
    public bool Snap { get; set; } = true;
    public bool OverlapTaskbar { get; set; } = true;
    public bool SaveLayout { get; set; } = true;
    public bool ControlBar { get; set; }
    public int RotateMinutes { get; set; }
    public double Speed { get; set; } = 1;
    public double Scale { get; set; } = 1;
    static Settings? ReadFile(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var o = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file));
                if (o is { Folders: not null, Profiles: not null, Groups: not null, Favorites: not null, Last: not null, Remembered: not null, RenderChoices: not null } && o.Scale is >= .2 and <= 3 && o.Speed is >= .1 and <= 4) return o;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }
    // Both launch modes use one desktop. Never persist the unrestricted switch.
    public static Settings Read(string? directory = null)
    {
        directory ??= Home;
        var current = ReadFile(Path.Combine(directory, "desktop.json"));
        if (current != null) return current;
        var previous = new[] { "settings.json", "testing.json" }.Select(n => Path.Combine(directory, n))
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).Select(ReadFile).OfType<Settings>().ToList();
        var result = previous.FirstOrDefault(p => p.Last.Count > 0) ?? previous.FirstOrDefault() ?? new();
        foreach (var other in previous.Where(p => p != result))
        {
            result.Favorites.UnionWith(other.Favorites);
            foreach (var pair in other.Groups) result.Groups.TryAdd(pair.Key, pair.Value);
            foreach (var pair in other.Folders) result.Folders.TryAdd(pair.Key, pair.Value);
            foreach (var pair in other.Profiles) result.Profiles.TryAdd(pair.Key, pair.Value);
            if (other.Last.Count > 0) result.Groups.TryAdd("Other previous desktop", other.Last);
        }
        return result;
    }
    public void Write(string? directory = null)
    {
        directory ??= Home;
        Directory.CreateDirectory(directory);
        string dest = Path.Combine(directory, "desktop.json");
        File.WriteAllText(dest + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(dest + ".tmp", dest, true);
    }
}
