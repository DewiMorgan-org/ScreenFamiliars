global using System.IO;
using System.Collections.Concurrent;
using ScreenFamiliars;

if (!args.Contains("--local"))
{
    var red = Pixels.Decode(1, 1, 4, new byte[] { 200, 0, 0, 128 }, false);
    if (!red.Data.SequenceEqual(new byte[] { 0, 0, 100, 128 })) throw new Exception("alpha");
    var dxt = Pixels.Decode(4, 4, 10, new byte[] { 0, 248, 0, 0, 0, 0, 0, 0 }, false);
    if (dxt.Data[2] != 255 || dxt.Data[3] != 255) throw new Exception("DXT1");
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
        catch (Exception ex) { if (!args.Contains("--all")) Console.WriteLine(ex); else Console.WriteLine(entry.Key + " " + ex.GetBaseException().Message); status = ex.GetType().Name + " " + ex.Message.Split(' ').First(); }
        results.AddOrUpdate(entry.Category + " " + status, 1, (_, n) => n + 1);
    });
    foreach (var item in results.OrderBy(i => i.Key)) Console.WriteLine($"{item.Key}: {item.Value}");
}
foreach (var notice in restricted.Notices) Console.WriteLine(notice);
