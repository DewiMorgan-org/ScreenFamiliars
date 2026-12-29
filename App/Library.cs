using System.Text.RegularExpressions;

namespace ScreenFamiliars;

record Game(string Id, string Title, string AppId)
{
    public static readonly Game[] All = [new("HornyVilla", "Horny Villa", "2903690"), new("SlutSquad", "Slut Squad", "3554940"), new("IsekaiWaifuOverlord", "Isekai Waifu Overlord", "3850550")];
    public string SaveDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "GreenT", Id);
    public IEnumerable<string> SaveFiles() => !Directory.Exists(SaveDir) ? [] :
        Directory.EnumerateFiles(SaveDir).Where(p => Id == "SlutSquad" ? p.EndsWith(".scc", StringComparison.OrdinalIgnoreCase) : Path.GetExtension(p) == "" && Path.GetFileName(p).Length >= 8).OrderByDescending(File.GetLastWriteTimeUtc);
}
record Entry(Game Game, int Id, string Category, string FileName, string Name)
{
    public string AssetName { get; init; } = "";
    public string Key => $"{Game.Id}/{Category}/{Id}";
    public string Label => $"{Game.Title}  ·  {Category} {Id}";

    internal static string DisplayName(string asset, string category, int id)
    {
        // Normalize export conventions only. Localized Gallery names stay verbatim.
        string text = category == "Hero" ? Regex.Replace(asset, @"^\d+_battle_", "") : asset;
        text = Regex.Replace(text, @"(^Dialog_|_SkeletonData$|Stories(?=_|$))", "");
        var words = Regex.Split(text, @"[_\s]+|(?<=[\p{Ll}\d])(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll})");
        var title = string.Join(" ", words.Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        return title.Length == 0 || int.TryParse(title, out _) ? $"{category} {id}" : title;
    }
}
sealed class Library
{
    public readonly List<Entry> Items = [];
    public readonly List<string> Notices = [];
    readonly Dictionary<string, Entry> aliases = [];
    public Entry? SavedEntry(string key) => Items.FirstOrDefault(e => e.Key == key) ?? aliases.GetValueOrDefault(key);

    // These shipped portrait bundles contain the same skeleton, atlas and
    // animated texture. Only their separate static portraits differ. Restrict
    // the correction to verified files so future replacements appear normally.
    void ConsolidatePortraits(Game game)
    {
        Entry? Known(int id, string digest)
        {
            var row = Items.FirstOrDefault(e => e.Game == game && e.Category == "Portrait" && e.Id == id);
            if (row == null) return null;
            using var stream = File.OpenRead(row.FileName);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)) == digest ? row : null;
        }
        var original = Known(1104, "70335F19D355EDA4BCB7988E10614D6113CFEA531DED6E721C2164428D012EFE");
        var eventCopy = Known(340002, "98F3D02DD0A351FE586E5059E493EA1BA372256EC64BCCB925851685AD64EF09");
        var unrelated = Known(1105, "CB22EF59F2A43B241FD33F8A3FA737CD80D83FAC8725F8BD5E4988D477C8C055");
        if (original != null && eventCopy != null)
        {
            aliases[eventCopy.Key] = original;
            Items.Remove(eventCopy);
        }
        if (unrelated != null)
        {
            if ((original ?? eventCopy) is Entry correct) aliases[unrelated.Key] = correct;
            Items.Remove(unrelated);
        }
    }
    // Labels are display hints only. They never add models or confer ownership.
    internal static Dictionary<int, string> ReadLabels(string file)
    {
        var labels = new Dictionary<int, string>();
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) return labels;
            foreach (string line in File.ReadLines(file))
            {
                int split = line.IndexOf('\t');
                if (split < 1 || !int.TryParse(line.AsSpan(0, split), out int id) || id <= 0) continue;
                string title = line[(split + 1)..].Trim();
                if (title.Length is > 0 and <= 200 && !title.Any(char.IsControl)) labels[id] = title;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { labels.Clear(); }
        return labels;
    }
    public Library(Settings options, bool unrestricted)
    {
        var villaLabels = ReadLabels(Path.Combine(Settings.Home, "villa-names.tsv"));
        foreach (var g in Game.All)
        {
            try
            {
                var path = options.Folders.GetValueOrDefault(g.Id);
                if (string.IsNullOrEmpty(path)) path = Steam.Find(g.AppId, g.Id);
                if (!Steam.Valid(path, g.Id)) { Notices.Add(g.Title + " — not found. Choose the game folder in Settings."); continue; }
                var root = Path.Combine(path, g.Id + "_Data", "StreamingAssets", "Standalone");
                Ownership? owned = null;
                if (!unrestricted)
                {
                    var saves = g.SaveFiles().ToArray();
                    if (saves.Length == 0) { Notices.Add(g.Title + " — no save. Play for a bit, then refresh to load your unlocks."); continue; }
                    var save = saves.Length == 1 ? saves[0] : saves.FirstOrDefault(f => Path.GetFileName(f) == options.Profiles.GetValueOrDefault(g.Id));
                    if (save == null) { Notices.Add(g.Title + " — choose a save in Settings."); continue; }
                    owned = Ownership.Read(g.Id, save);
                }
                int before = Items.Count;
                void Scan(string sub, string category, string? child = null)
                {
                    string dir = Path.Combine(root, sub);
                    if (!Directory.Exists(dir)) return;
                    foreach (string item in Directory.EnumerateFileSystemEntries(dir))
                    {
                        if (!int.TryParse(Path.GetFileName(item), out int id) || id < 0) continue;
                        if (owned != null && !owned.Characters.Contains(id) && !(child != null && owned.Skins.Contains(id))) continue;
                        string file = child == null ? item : Path.Combine(item, child);
                        if (!File.Exists(file)) continue;
                        string manifest = file + ".manifest";
                        var lines = File.Exists(manifest) ? File.ReadAllLines(manifest) : [];
                        if (lines.Length > 0 && !lines.Any(line => line.Trim() == "- Class: 49")) continue;
                        var asset = lines.FirstOrDefault(l => l.StartsWith("- Assets/"));
                        string raw = Path.GetFileNameWithoutExtension(asset ?? "").Trim();
                        string name = g.Id == "HornyVilla" && villaLabels.TryGetValue(id, out var localized)
                            ? localized : Entry.DisplayName(raw, category, id);
                        Items.Add(new(g, id, category, file, name) { AssetName = raw });
                    }
                }
                if (g.Id != "IsekaiWaifuOverlord") Scan("employee/skins", "Villa", "animation");
                if (g.Id == "SlutSquad") Scan("employee", "Card");
                if (g.Id == "IsekaiWaifuOverlord") Scan("battler/hero", "Hero");
                Scan("employee/stories", "Portrait");
                if (g.Id == "HornyVilla") ConsolidatePortraits(g);
                if (before == Items.Count) Notices.Add(g.Title + " — no matching animations yet. Unlock a character and refresh.");
            }
            catch (Exception) { Notices.Add(g.Title + " — unable to read the library or save. Check Settings and refresh after saving."); }
        }
        Items.Sort((a, b) => a.Game == b.Game ? a.Id != b.Id ? a.Id.CompareTo(b.Id) : string.CompareOrdinal(a.Category, b.Category) :
            Array.IndexOf(Game.All, a.Game).CompareTo(Array.IndexOf(Game.All, b.Game)));
    }
}
