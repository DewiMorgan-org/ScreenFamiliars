global using System.IO;
using System.Collections.Concurrent;
using ScreenFamiliars;

if (args.Contains("--compare-villa"))
{
    if (!args.Contains("--local")) throw new ArgumentException("Use --local to opt into the installed game scan.");
    Environment.ExitCode = VillaComparison.Run();
    return;
}

if (!args.Contains("--local"))
{
    UpdateChecks.Run();
    if (Player.DetailFor(.65) != 1 || Player.DetailFor(1.26) != 1.5 || Player.DetailFor(3.5) != 3.5 ||
        Player.DetailFor(7) != 7 || Player.DetailFor(12) != 8) throw new Exception("Zoom resolution");
    byte[] ink = new byte[5 * 5 * 4];
    ink[3] = 15;
    if (VillaComparison.Measure(ink, 5, 5) != default) throw new Exception("Empty frame");
    ink[4 * 6 + 3] = 16;
    ink[4 * 13 + 3] = 255;
    if (VillaComparison.Measure(ink, 5, 5) != new VillaComparison.Ink(3, 2, 2, false)) throw new Exception("Visible bounds");
    ink[3] = 255;
    if (!VillaComparison.Measure(ink, 5, 5).Edge ||
        !VillaComparison.Significant(new(10, 12, 100, false), new(12, 12, 100, false)) ||
        !VillaComparison.Significant(new(12, 12, 135, false), new(12, 12, 100, false)) ||
        VillaComparison.Significant(new(11, 12, 100, false), new(12, 12, 105, false)))
        throw new Exception("Frame comparison");
    using var notices = new StreamReader(typeof(Pixels).Assembly.GetManifestResourceStream("ThirdPartyNotices")!);
    if (!notices.ReadToEnd().Contains("UnityCrunch")) throw new Exception("Missing decoder notices");
    if (Entry.DisplayName("MrsLaviniaStories", "Portrait", 42) != "Mrs Lavinia" ||
        Entry.DisplayName("KlaraLederhosen", "Villa", 42) != "Klara Lederhosen" ||
        Entry.DisplayName("PilotStories_Winter", "Portrait", 42) != "Pilot Winter" ||
        Entry.DisplayName("Dialog_LauraBP_SkeletonData", "Portrait", 42) != "Laura BP" ||
        Entry.DisplayName("10_battle_dark_archer", "Hero", 10) != "Dark Archer" ||
        Entry.DisplayName("", "Hero", 10) != "Hero 10")
        throw new Exception("Manifest names");
    var red = Pixels.Decode(1, 1, 4, new byte[] { 200, 0, 0, 128 }, false);
    if (!red.Data.SequenceEqual(new byte[] { 0, 0, 100, 128 })) throw new Exception("alpha");
    var dxt = Pixels.Decode(4, 4, 10, new byte[] { 0, 248, 0, 0, 0, 0, 0, 0 }, false);
    if (dxt.Data[2] != 255 || dxt.Data[3] != 255) throw new Exception("DXT1");
    // Mode 6. All endpoints, shared bits and indices set to one give opaque white.
    byte[] block = Enumerable.Repeat((byte)255, 16).ToArray();
    block[0] = 0xC0;
    if (Pixels.Decode(4, 4, 25, block, false).Data.Any(b => b != 255)) throw new Exception("BC7");
    foreach (int format in new[] { 25, 29 })
    {
        try { Pixels.Decode(4, 4, format, new byte[12], false); throw new Exception("Truncated compressed texture"); }
        catch (InvalidDataException) { }
    }
    var missing = new Settings(); foreach (var game in Game.All) missing.Folders[game.Id] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
    if (new Library(missing, false).Items.Count != 0) throw new Exception("Missing game");
    string labels = Path.GetTempFileName();
    try
    {
        File.WriteAllText(labels, "42\tDisplay name\n0\tbad\ninvalid\n23\tbad\tfield");
        var names = Library.ReadLabels(labels);
        if (names.Count != 1 || names[42] != "Display name") throw new Exception("Local labels");
    }
    finally { File.Delete(labels); }
    string settings = Directory.CreateTempSubdirectory("screenfamiliars-").FullName;
    try
    {
        var item = new Placement("test", "model", "clip", -300, 112, 1.7, .65,
            Flip: true, Locked: true, Through: true, Top: false, Paused: true, DesktopId: Guid.NewGuid(), Playhead: .91);
        var original = new Settings { Last = [item], Scale = 1.1, Speed = 1.3, Paused = true };
        File.WriteAllText(Path.Combine(settings, "testing.json"), System.Text.Json.JsonSerializer.Serialize(original));
        File.WriteAllText(Path.Combine(settings, "settings.json"), "{}");
        var migrated = Settings.Read(settings);
        if (!migrated.OverlapTaskbar) throw new Exception("Taskbar overlap default");
        if (migrated.LimitToMonitor) throw new Exception("Expected free placement by default");
        migrated.LimitToMonitor = true;
        migrated.OverlapTaskbar = false;
        if (migrated.Last.Single() != item) throw new Exception("Layout migration");
        migrated.Remembered[item.Key] = item;
        migrated.Groups["test"] = [item, item with { X = 12, NativeRender = false }];
        migrated.RenderChoices["test/model"] = false;
        migrated.Write(settings);
        var saved = Settings.Read(settings);
        if (!saved.LimitToMonitor || saved.OverlapTaskbar || saved.Groups["test"][1].NativeRender != false || saved.RenderChoices["test/model"] ||
            saved.Last.Single() != item || saved.Remembered["test"] != item || saved.Speed != 1.3 ||
            saved.Groups["test"][1].X != 12 || saved.Scale != 1.1 || !saved.Paused) throw new Exception("Layout round trip");
    }
    finally
    {
        foreach (string file in new[] { "testing.json", "settings.json", "desktop.json" }) File.Delete(Path.Combine(settings, file));
        Directory.Delete(settings);
    }
    Console.WriteLine("Passed layout migration, per-pet state and named layout round trip.");
    Console.WriteLine("Passed texture and missing-game checks."); return;
}
foreach (var d in Steam.Libraries()) Console.WriteLine("Detected Steam library.");
var restricted = new Library(new(), false);
var all = new Library(new(), true);
var keys = restricted.Items.Select(x => x.Key).ToHashSet();
foreach (var game in Game.All)
{
    if (args.Contains("--villa") && game.Id != "HornyVilla") continue;
    var files = all.Items.Where(e => e.Game == game).ToArray();
    Console.WriteLine($"{game.Id}: {files.Count(e => keys.Contains(e.Key))} eligible / {files.Length} candidates");
    if (!args.Contains("--all")) files = files.GroupBy(e => e.Category).Select(g => g.FirstOrDefault(x => x.Id == (x.Category == "Villa" ? 10104 : x.Category == "Portrait" ? 1017 : -1)) ?? g.FirstOrDefault(x => keys.Contains(x.Key)) ?? g.First()).ToArray();
    var results = new ConcurrentDictionary<string, int>();
    Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 3 }, entry =>
    {
        string status;
        try
        {
            var reader = new Bundle(entry.FileName);
            var model = reader.Models.FirstOrDefault();
            if (model == null) status = "no skeleton";
            else
            {
                var scene = reader.Load(model);
                var clip = scene.Animations.OrderByDescending(c => c.Value).First();
                if (entry.Game.Id == "HornyVilla" && entry.Category == "Villa"
                    && entry.Id is 1021 or 12602 or 1026 or 1031 or 1043 or 1113 or 1007 or 1077 or 1086 or 1107 or 11407)
                {
                    if (scene is not InstalledPlayer) throw new Exception("Unexpected pose fallback");
                    var alternate = reader.Load(model, false);
                    alternate.Paint(alternate.DefaultClip, 0);
                    if (alternate is not JsonPlayer || !alternate.HasInk()) throw new Exception("Alternate renderer regression");
                    if (entry.Id == 1021 && alternate.Details.Contains("complex path"))
                        throw new Exception("Skipped body path");
                    foreach (var player in new[] { scene, alternate })
                    {
                        int w = player.W, h = player.H;
                        player.SetDetail(3.5);
                        player.Paint(clip.Key, 0);
                        if (player.PixelWidth != Math.Ceiling(w * 3.5) || player.PixelHeight != Math.Ceiling(h * 3.5) ||
                            player.Frame.Length != 4 * player.PixelWidth * player.PixelHeight || !player.HasInk())
                            throw new Exception("Enlarged frame regression");
                        player.SetDetail(1);
                        player.Paint(clip.Key, 0);
                        if (player.PixelWidth != w || player.PixelHeight != h || !player.HasInk())
                            throw new Exception("Zoom reset regression");
                    }
                }
                var hashes = new HashSet<int>();
                for (int k = 0; k < (args.Contains("--all") ? 2 : 6); k++)
                {
                    scene.Paint(clip.Key, k * clip.Value / 7);
                    if (scene.HasInk()) hashes.Add(BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(scene.Frame)));
                }
                status = hashes.Count > 1 ? "moving" : hashes.Count == 1 ? "still" : "empty";
                if (entry.Key == "HornyVilla/Villa/12303")
                {
                    // This asset's exported origin is far outside its animated pose.
                    int visible = 0;
                    for (int i = 3; i < scene.Frame.Length; i += 4)
                        if (scene.Frame[i] > 10) visible++;
                    if (status != "moving" || visible < scene.Frame.Length / 40)
                    {
                        Environment.ExitCode = 1;
                        Console.Error.WriteLine("Animated bounds regression");
                    }
                }
                if (status == "still")
                {
                    Console.WriteLine($"{entry.Key} {entry.Name} · {model} · eligible {keys.Contains(entry.Key)}");
                    foreach (var animation in scene.Animations)
                    {
                        hashes.Clear();
                        for (int k = 0; k < 40; k++)
                        {
                            scene.Paint(animation.Key, k * animation.Value / 40);
                            if (scene.HasInk()) hashes.Add(BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(scene.Frame)));
                        }
                        Console.WriteLine($"{animation.Key} {animation.Value:F2}s · {hashes.Count} distinct frames of 40");
                        if (hashes.Count > 1) status = "moving";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            if (!args.Contains("--all")) Console.WriteLine(ex);
            else Console.WriteLine(entry.Key + " " + ex.GetBaseException().Message);
            status = ex.GetType().Name + " " + ex.Message.Split(' ').First();
        }
        results.AddOrUpdate(entry.Category + " " + status, 1, (_, n) => n + 1);
    });
    foreach (var item in results.OrderBy(i => i.Key)) Console.WriteLine($"{item.Key}: {item.Value}");
}
foreach (var notice in restricted.Notices) Console.WriteLine(notice);
