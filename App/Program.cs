global using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Threading;
using System.Diagnostics;
using System.Text;
using System.Security.Principal;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace ScreenFamiliars;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check-runtime"]) return 0;
        bool all = args.Contains("--unrestricted");
        string channel = "ScreenFamiliars.2." + WindowsIdentity.GetCurrent().User!.Value + "." + Process.GetCurrentProcess().SessionId;
        int id = 0; int pos = Array.IndexOf(args, "--villa");
        if (pos >= 0 && (pos + 1 >= args.Length || !int.TryParse(args[pos + 1], out id) || id <= 0)) return 2;
        using var gate = new Mutex(true, channel, out bool owner);
        if (!owner)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(15000); client.Write(BitConverter.GetBytes(id)); client.WriteByte(all ? (byte)1 : (byte)0); return 0;
            }
            catch (IOException) { return 1; }
            catch (TimeoutException) { return 1; }
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var host = new Desktop(all);
            app.Startup += async (_, _) =>
            {
                await host.Start(id, args.Contains("--startup"));
                _ = Listen(host, channel);
            };
            return app.Run();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "ScreenFamiliars"); return 1; }
        finally { gate.ReleaseMutex(); }
    }
    static async Task Listen(Desktop host, string name)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                byte[] request = new byte[5]; using var deadline = new CancellationTokenSource(3000);
                await pipe.ReadExactlyAsync(request, deadline.Token);
                int id = BitConverter.ToInt32(request);
                host.SwitchLibrary(request[4] == 1);
                if (id > 0) await host.FloatVilla(id); else host.Browse();
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(250); }
        }
    }
}

sealed class Desktop
{
    public bool All { get; private set; }
    public readonly Settings Options;
    public readonly List<Pet> Pets = [];
    public Library Catalog = null!;
    readonly Forms.NotifyIcon tray;
    readonly LibraryWindow browser;
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly HwndSource hotkeys;
    readonly SemaphoreSlim decode = new(1, 1);
    public bool Paused { get => Options.Paused; set { Options.Paused = value; Changed(); } }
    public bool Hidden, Closing;
    bool ready, restoring;
    readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly List<Placement> unavailable = [];
    bool full;
    Window? bar;
    DateTime rotate = DateTime.UtcNow;
    public string Title => All ? "ScreenFamiliars · Unrestricted" : "ScreenFamiliars";
    public Desktop(bool all)
    {
        All = all; Options = Settings.Read();
        autosave.Tick += (_, _) => Save();
        browser = new(this);
        var menu = new Forms.ContextMenuStrip();
        void Add(string label, Action click) => menu.Items.Add(label, null, (_, _) => click());
        Add("Open library", () => Browse()); Add("Control bar", ToggleBar); Add("Pause / Play all", () => Paused = !Paused);
        Add("Hide / Show all", ToggleHide); Add("Recover all pets", Recover);
        Add("Check for updates", CheckUpdates);
        Add("Settings", () => { if (Catalog != null) browser.Preferences(); }); Add("Exit", Exit);
        System.Drawing.Icon? trayIcon = null;
        if (Environment.ProcessPath is string exe)
        {
            try { trayIcon = System.Drawing.Icon.ExtractIcon(exe, 0, Forms.SystemInformation.SmallIconSize.Width); }
            catch (Exception ex) when (ex is IOException or ArgumentException or System.ComponentModel.Win32Exception) { }
        }
        tray = new Forms.NotifyIcon { Icon = trayIcon ?? System.Drawing.SystemIcons.Application, Visible = true, Text = Title, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => Browse();
        hotkeys = new HwndSource(new HwndSourceParameters(Title) { ParentWindow = new IntPtr(-3) });
        hotkeys.AddHook((IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (message == 0x0312) { ToggleHide(); handled = true; }
            return IntPtr.Zero;
        });
        if (!Native.RegisterHotKey(hotkeys.Handle, 1, 0x4003, 0x48)) browser.NoShortcut();
        int desktopTicks = 0;
        watch.Tick += (_, _) =>
        {
            if (++desktopTicks == 5)
            {
                desktopTicks = 0;
                foreach (var pet in Pets) pet.CheckDesktop();
            }
            bool state = Options.HideFullscreen && Native.Fullscreen();
            if (full != state) { full = state; ApplyVisibility(); }
            if (Options.RotateMinutes > 0 && (DateTime.UtcNow - rotate).TotalMinutes >= Options.RotateMinutes && !Paused && !full && !Hidden && Pets.Count > 0)
            {
                rotate = DateTime.UtcNow; _ = Shuffle(Pets[Random.Shared.Next(Pets.Count)]);
            }
        };
        watch.Start();
        Application.Current.Exit += (_, _) => { Native.UnregisterHotKey(hotkeys.Handle, 1); hotkeys.Dispose(); tray.Dispose(); trayIcon?.Dispose(); };
        Application.Current.SessionEnding += (_, _) => Save();
    }
    public async Task Start(int id, bool startup)
    {
        Catalog = await Task.Run(() => new Library(Options, All));
        browser.Populate();
        if (Options.Restore && Options.Last.Count > 0) await Restore(Options.Last.ToList());
        ready = true;
        if (id > 0 && !Pets.Any(p => p.Entry.Key == $"HornyVilla/Villa/{id}")) await FloatVilla(id);
        if (Options.ControlBar && bar == null) ToggleBar();
        if (Pets.Count == 0 || (!startup && id == 0)) Browse();
    }
    public void SwitchLibrary(bool all)
    {
        All = all;
        tray.Text = browser.Title = Title;
        Refresh();
    }
    public void Refresh()
    {
        Catalog = new Library(Options, All);
        browser.Populate();
    }
    public void Browse(Pet? replace = null)
    {
        if (Catalog == null) return;
        Hidden = false; ApplyVisibility();
        browser.Replace = replace; browser.Show(); browser.WindowState = WindowState.Normal; browser.Activate();
    }
    public async Task FloatVilla(int id)
    {
        var entry = Catalog.Items.FirstOrDefault(x => x.Game.Id == "HornyVilla" && x.Category == "Villa" && x.Id == id);
        if (entry == null) { Browse(); browser.Message("This animation is unavailable in the local save. Save the game and refresh."); return; }
        if (!await Add(entry, Options.Remembered.GetValueOrDefault(entry.Key))) Browse();
    }
    bool checkingUpdates;
    internal async void CheckUpdates()
    {
        if (checkingUpdates || Closing) return;
        checkingUpdates = true;
        try
        {
            var assembly = typeof(Desktop).Assembly;
            string current = ((System.Reflection.AssemblyInformationalVersionAttribute)
                Attribute.GetCustomAttribute(assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute))!)
                .InformationalVersion.Split('+')[0];
            var root = Path.Combine(Settings.Home, "Updates");
            var path = await Task.Run(() => DesktopUpdates.ReleaseClient.Download(
                DesktopUpdates.ReleaseVersion.Viewer, current, root, DesktopUpdates.ReleaseClient.PublicFile,
                DesktopUpdates.ReleaseVersion.ViewerExe));
            if (Closing) return;
            if (path == null)
            {
                MessageBox.Show($"ScreenFamiliars {current} is up to date.", "ScreenFamiliars");
                return;
            }
            var folder = Path.GetDirectoryName(path)!;
            MessageBox.Show($"Downloaded and verified {Path.GetFileName(folder)}.\n\n{path}\n\nExit from the tray before replacing your copy. The download folder will open now.",
                "ScreenFamiliars update");
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            if (!Closing) MessageBox.Show("Could not check or download updates.\n" + ex.GetBaseException().Message,
                "ScreenFamiliars", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { checkingUpdates = false; }
    }

    public void ChooseRenderer(Entry entry, string model, bool native)
    {
        Options.RenderChoices[entry.Key + "/" + model] = native;
        Changed();
    }
    public void RenderError(Exception error) =>
        tray.ShowBalloonTip(4000, "Kept the current renderer", error.GetBaseException().Message, Forms.ToolTipIcon.Warning);
    public async Task<(Player Scene, string Model, string[] Names)> Load(Entry entry, string? model = null,
        CancellationToken cancel = default, string? clip = null, double time = 0, bool? native = null, bool strict = false)
    {
        await decode.WaitAsync(cancel);
        try
        {
            var choices = new Dictionary<string, bool>(Options.RenderChoices);
            return await Task.Run(() =>
            {
                cancel.ThrowIfCancellationRequested();
                var bundle = new Bundle(entry.FileName); var names = bundle.Models;
                if (!All && names.Length > 1 && entry.Category == "Portrait" && model == null)
                    throw new InvalidDataException("Multiple portraits share this file. Their individual unlocks could not be confirmed.");
                string chosen = model ?? names.FirstOrDefault() ?? throw new InvalidDataException("No supported animation in this bundle.");
                if (!names.Contains(chosen)) throw new InvalidDataException("This model has changed.");
                bool? preference = native;
                if (preference == null && choices.TryGetValue(entry.Key + "/" + chosen, out var choice)) preference = choice;
                Player Ready(bool? useNative)
                {
                    var scene = bundle.Load(chosen, useNative);
                    scene.Paint(clip != null && scene.Animations.ContainsKey(clip) ? clip : scene.DefaultClip, time);
                    return scene;
                }
                Player scene;
                try { scene = Ready(preference); }
                catch (Exception e) when (!strict && preference != null && e is not OutOfMemoryException)
                {
                    // An old preference should never strand a pet after a game update.
                    scene = Ready(null);
                }
                return (scene, chosen, names);
            }, cancel);
        }
        finally { decode.Release(); }
    }
    public async Task<bool> Add(Entry entry, Placement? saved = null, Pet? replace = null)
    {
        try
        {
            var data = await Load(entry, saved?.Model, clip: saved?.Clip, time: saved?.Playhead ?? 0, native: saved?.NativeRender);
            if (Closing || (!restoring && !Catalog.Items.Contains(entry) && !Pets.Any(p => p.Entry == entry))) return false;
            var pet = new Pet(this, entry, data.Scene, data.Model, saved);
            if (replace != null && Pets.Contains(replace)) { pet.Left = replace.Left; pet.Top = replace.Top; }
            Pets.Add(pet); pet.Show(); pet.Snap(false); pet.RestoreDesktop(saved?.DesktopId ?? Guid.Empty); ApplyVisibility();
            replace?.Close(); Changed(); return true;
        }
        catch (Exception ex) { browser.Message("Could not open " + entry.Label + ". " + ex.GetBaseException().Message); return false; }
    }
    public async Task Shuffle(Pet? target)
    {
        var choices = Catalog.Items.Where(x => Options.Favorites.Count == 0 || Options.Favorites.Contains(x.Key)).ToArray();
        if (choices.Length > 0) await Add(choices[Random.Shared.Next(choices.Length)], null, target);
    }
    public List<Placement> Layout() => Pets.Select(x => x.Position()).ToList();
    public async Task Restore(List<Placement> saved)
    {
        if (restoring) return;
        restoring = true;
        var old = Pets.ToArray();
        var missing = new List<Placement>();
        try
        {
            // Resolve previously saved keys separately. Never expose other entries
            // from this lookup in search, random rotation or the library.
            Library? installed = null;
            foreach (var pos in saved)
            {
                var entry = Catalog.SavedEntry(pos.Key);
                if (entry == null && !All)
                {
                    installed ??= await Task.Run(() => new Library(Options, true));
                    entry = installed.SavedEntry(pos.Key);
                }
                if (entry == null || !await Add(entry, pos)) missing.Add(pos);
            }
            if (missing.Count < saved.Count || old.Length == 0)
            {
                foreach (var p in old) p.Close();
                unavailable.Clear(); unavailable.AddRange(missing);
            }
            if (missing.Count > 0) browser.Message($"{missing.Count} saved pets could not be loaded. Check the installed games.");
        }
        finally { restoring = false; Changed(); }
    }
    void Recover()
    {
        Hidden = false; foreach (var pet in Pets) { pet.Recover(); }
        Changed();
        ApplyVisibility();
    }
    public void ToggleHide()
    {
        Hidden = !Hidden;
        if (Hidden) browser.Hide();
        ApplyVisibility();
    }
    void ApplyVisibility()
    {
        foreach (var p in Pets) p.Visibility = Hidden || full ? Visibility.Hidden : Visibility.Visible;
        if (bar != null) bar.Visibility = Hidden || full ? Visibility.Hidden : Visibility.Visible;
    }
    public void ToggleBar()
    {
        if (bar != null) { bar.Close(); return; }
        bar = Tools.Bar(this); Options.ControlBar = true;
        bar.Closed += (_, _) => { bar = null; if (!Closing) { Options.ControlBar = false; Save(); } };
        bar.Show(); ApplyVisibility(); Changed();
    }
    public void Changed()
    {
        if (!ready || restoring || Closing) return;
        autosave.Stop(); autosave.Start();
    }
    public void Remember(Placement placement)
    {
        if (Options.SaveLayout) Options.Remembered[placement.Key] = placement;
    }
    public void Save()
    {
        autosave.Stop();
        if (!ready || restoring) return;
        if (Options.SaveLayout)
        {
            Options.Last = Layout();
            foreach (var placement in Options.Last) Remember(placement);
            Options.Last.AddRange(unavailable);
        }
        else { Options.Last.Clear(); Options.Remembered.Clear(); }
        try { Options.Write(); } catch (Exception ex) { browser.Message("Could not save settings. " + ex.Message); }
    }
    public void Exit()
    {
        Closing = true; Save(); watch.Stop(); tray.Visible = false; Application.Current.Shutdown();
    }
}
