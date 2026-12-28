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
        bool all = args.Contains("--unrestricted");
        string channel = "ScreenFamiliars.1." + WindowsIdentity.GetCurrent().User!.Value + "." + Process.GetCurrentProcess().SessionId + (all ? ".test" : "");
        int id = 0; int pos = Array.IndexOf(args, "--villa");
        if (pos >= 0 && (pos + 1 >= args.Length || !int.TryParse(args[pos + 1], out id) || id <= 0)) return 2;
        using var gate = new Mutex(true, channel, out bool owner);
        if (!owner)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(3500); client.Write(BitConverter.GetBytes(id)); return 0;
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
                byte[] request = new byte[4]; using var deadline = new CancellationTokenSource(3000);
                await pipe.ReadExactlyAsync(request, deadline.Token);
                int id = BitConverter.ToInt32(request);
                if (id > 0) await host.FloatVilla(id); else host.Browse();
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(250); }
        }
    }
}

sealed class Desktop
{
    public readonly bool All;
    public readonly Settings Options;
    public readonly List<Pet> Pets = [];
    public Library Catalog = null!;
    readonly Forms.NotifyIcon tray;
    readonly LibraryWindow browser;
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly HwndSource hotkeys;
    readonly SemaphoreSlim decode = new(1, 1);
    public bool Paused, Hidden, Closing;
    bool full;
    Window? bar;
    DateTime rotate = DateTime.UtcNow;
    public string Title => All ? "ScreenFamiliars · Unrestricted" : "ScreenFamiliars";
    public Desktop(bool all)
    {
        All = all; Options = Settings.Read(all);
        browser = new(this);
        var menu = new Forms.ContextMenuStrip();
        void Add(string label, Action click) => menu.Items.Add(label, null, (_, _) => click());
        Add("Open library", () => Browse()); Add("Control bar", ToggleBar); Add("Pause / Play all", () => Paused = !Paused);
        Add("Hide / Show all", ToggleHide); Add("Recover all pets", Recover);
        Add("Settings", () => { if (Catalog != null) browser.Preferences(); }); Add("Exit", Exit);
        tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true, Text = Title, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => Browse();
        hotkeys = new HwndSource(new HwndSourceParameters(Title) { ParentWindow = new IntPtr(-3) });
        hotkeys.AddHook((IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (message == 0x0312) { ToggleHide(); handled = true; }
            return IntPtr.Zero;
        });
        if (!Native.RegisterHotKey(hotkeys.Handle, 1, 0x4003, 0x48)) browser.NoShortcut();
        watch.Tick += (_, _) =>
        {
            bool state = Options.HideFullscreen && Native.Fullscreen();
            if (full != state) { full = state; ApplyVisibility(); }
            if (Options.RotateMinutes > 0 && (DateTime.UtcNow - rotate).TotalMinutes >= Options.RotateMinutes && !Paused && !full && !Hidden && Pets.Count > 0)
            {
                rotate = DateTime.UtcNow; _ = Shuffle(Pets[Random.Shared.Next(Pets.Count)]);
            }
        };
        watch.Start();
        Application.Current.Exit += (_, _) => { Native.UnregisterHotKey(hotkeys.Handle, 1); hotkeys.Dispose(); tray.Dispose(); };
        Application.Current.SessionEnding += (_, _) => Save();
    }
    public async Task Start(int id, bool startup)
    {
        Catalog = await Task.Run(() => new Library(Options, All));
        browser.Populate();
        if (id > 0) await FloatVilla(id);
        else if (Options.Restore && Options.Last.Count > 0) await Restore(Options.Last.ToList());
        if (Options.ControlBar && bar == null) ToggleBar();
        if (Pets.Count == 0 || (!startup && id == 0)) Browse();
    }
    public void Refresh()
    {
        Catalog = new Library(Options, All);
        foreach (var p in Pets.ToArray()) if (!Catalog.Items.Any(e => e.Key == p.Entry.Key)) p.Close();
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
        if (entry == null && !All) { Refresh(); entry = Catalog.Items.FirstOrDefault(x => x.Game.Id == "HornyVilla" && x.Category == "Villa" && x.Id == id); }
        if (entry == null) { Browse(); browser.Message("This animation is unavailable in the local save. Save the game and refresh."); return; }
        if (!await Add(entry)) Browse();
    }
    public async Task<(Player Scene, string Model, string[] Names)> Load(Entry entry, string? model = null, CancellationToken cancel = default, string? clip = null)
    {
        await decode.WaitAsync(cancel);
        try
        {
            return await Task.Run(() =>
            {
                cancel.ThrowIfCancellationRequested();
                var bundle = new Bundle(entry.FileName); var names = bundle.Models;
                if (!All && names.Length > 1 && entry.Category == "Portrait")
                    throw new InvalidDataException("Multiple portraits share this file. Their individual unlocks could not be confirmed.");
                string chosen = model ?? names.FirstOrDefault() ?? throw new InvalidDataException("No supported animation in this bundle.");
                if (!names.Contains(chosen)) throw new InvalidDataException("This model has changed.");
                var scene = bundle.Load(chosen);
                scene.Paint(clip != null && scene.Animations.ContainsKey(clip) ? clip : scene.DefaultClip, 0);
                return (scene, chosen, names);
            }, cancel);
        }
        finally { decode.Release(); }
    }
    public async Task<bool> Add(Entry entry, Placement? saved = null, Pet? replace = null)
    {
        try
        {
            var data = await Load(entry, saved?.Model, clip: saved?.Clip);
            if (Closing || !Catalog.Items.Contains(entry)) return false;
            var pet = new Pet(this, entry, data.Scene, data.Model, saved);
            if (replace != null && Pets.Contains(replace)) { pet.Left = replace.Left; pet.Top = replace.Top; }
            Pets.Add(pet); pet.Show(); pet.Snap(false); ApplyVisibility();
            replace?.Close(); return true;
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
        var old = Pets.ToArray(); bool success = false;
        foreach (var pos in saved)
        {
            var entry = Catalog.Items.FirstOrDefault(x => x.Key == pos.Key);
            if (entry != null) success |= await Add(entry, pos);
        }
        if (success) foreach (var p in old) p.Close();
    }
    void Recover()
    {
        Hidden = false; foreach (var pet in Pets) { pet.Recover(); }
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
        bar.Show(); ApplyVisibility();
    }
    public void Save()
    {
        if (Options.SaveLayout) Options.Last = Layout(); else Options.Last.Clear();
        try { Options.Write(All); } catch (Exception ex) { browser.Message("Could not save settings. " + ex.Message); }
    }
    public void Exit()
    {
        Closing = true; Save(); watch.Stop(); tray.Visible = false; Application.Current.Shutdown();
    }
}
