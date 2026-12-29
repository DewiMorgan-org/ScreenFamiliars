using ScreenFamiliars;
using System.Runtime.InteropServices;
using System.Windows;

static class Smoke
{
    sealed class Sample : Player
    {
        public override int W => 32;
        public override int H => 32;
        public override byte[] Frame { get; } = new byte[4096];
        public override Dictionary<string, double> Animations { get; } = new() { { "test", 1 } };
        public override string Details => "Test";
        public override void Paint(string clip, double time) => Frame[99] = 255;
    }
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var desk = new Desktop(false);
                var missing = new Settings();
                foreach (var game in Game.All) missing.Folders[game.Id] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
                desk.Catalog = new Library(missing, false);
                var window = new LibraryWindow(desk) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                desk.Catalog.Items.Add(new(Game.All[0], 42, "Villa", "", "Local name") { AssetName = "TestPilot" });
                desk.Catalog.Items.Add(new(Game.All[1], 43, "Card", "", "Pilot"));
                window.Populate();
                window.CategoryFilter.SelectedItem = "Villa";
                window.Query.Text = "pilot 42 local";
                if (window.Rows.Items.Count != 1 || window.Count.Text != "1 animation") throw new Exception("Combined filters");
                window.GameFilter.SelectedIndex = 2;
                if (window.CategoryFilter.SelectedIndex != 0 || window.Rows.Items.Count != 0) throw new Exception("Stale category");
                window.Query.Clear();
                if (window.Rows.Items.Count != 1) throw new Exception("Game filter");
                desk.Catalog.Items.Clear();
                window.GameFilter.SelectedIndex = 0;
                window.Populate(); window.Show();
                var sample = new Sample();
                window.ShowPlayer(sample, "test.json", null);
                if (!window.NativeRender.IsEnabled || window.Clips.Visibility != Visibility.Collapsed)
                    throw new Exception("Single clip controls");
                sample.Animations.Add("second", 1);
                window.ShowPlayer(sample, "test.skel", null);
                if (window.NativeRender.IsEnabled || window.Clips.Visibility != Visibility.Visible)
                    throw new Exception("Binary or multi-clip controls");
                var bar = Tools.Bar(desk); bar.Opacity = 0; bar.Show();
                var saved = new Placement("test", "sample", "test", 100, 120, .8, 1.4, Flip:true, Locked:true, Paused:true, Playhead:.2);
                var pet = new Pet(desk, new Entry(Game.All[0], 1, "Test", "", "Test"), new Sample(), "sample", saved) { Opacity = 0 };
                desk.Pets.Add(pet); pet.Show();
                await Task.Delay(160);
                desk.ToggleHide(); if (pet.IsVisible) throw new Exception("hide");
                desk.ToggleHide(); if (!pet.IsVisible || desk.Layout().Count != 1) throw new Exception("restore");
                var state = pet.Position();
                if (!state.Flip || !state.Locked || !state.Paused || state.Speed != 1.4 || state.Scale != .8 || state.Playhead != .2)
                    throw new Exception("Pet preferences");
                Console.WriteLine("Windows desktop ID available: " + (state.DesktopId != Guid.Empty));
                if (VirtualDesktops.Read(new System.Windows.Interop.WindowInteropHelper(window).Handle) != Guid.Empty
                    && state.DesktopId == Guid.Empty) throw new Exception("Missing virtual desktop identity");
                CheckTaskbar(desk, pet);
                pet.ResizePet(); pet.Owner.Close();
                if (desk.Pets.Count != 0) throw new Exception("dispose");
                if (args.Contains("--local"))
                {
                    desk.Hidden = true;
                    var installed = new Library(desk.Options, true);
                    var entry = installed.Items.First(e => e.Key == "HornyVilla/Villa/1021");
                    var model = new Bundle(entry.FileName).Models.First();
                    await desk.Restore([saved with { Key = entry.Key, Model = model, NativeRender = true }]);
                    if (desk.All || desk.Pets.Count != 1 || desk.Catalog.Items.Count != 0 || desk.Pets[0].IsVisible)
                        throw new Exception("Restored pet affected library filtering");
                    var subject = desk.Pets[0];
                    var before = subject.Position();
                    if (before.NativeRender != true) throw new Exception("Native default");
                    await subject.SwitchRenderer();
                    var changed = subject.Position();
                    if (changed != (before with { NativeRender = false })) throw new Exception("Switch changed pet state");
                    if ((await desk.Load(entry, model)).Scene is not JsonPlayer) throw new Exception("Forgot model preference");
                    await subject.SwitchRenderer();
                    if (subject.Position() != before) throw new Exception("Native switch back");
                    subject.Close();
                    Console.WriteLine("Passed live renderer round trip with placement, pause and playhead unchanged.");
                    Console.WriteLine("Restored one previously saved model with the flag off and an empty library.");
                    if (args.Contains("--layout"))
                    {
                        var prior = desk.Options.Last.ToList();
                        await desk.Restore(prior);
                        if (desk.Pets.Count != prior.Count || desk.Pets.Any(p => p.IsVisible) || desk.Catalog.Items.Count != 0)
                            throw new Exception("Could not restore the full saved desktop");
                        Console.WriteLine($"Verified {desk.Pets.Count} saved pets without writing settings.");
                        foreach (var p in desk.Pets.ToArray()) p.Close();
                    }
                }
                desk.Closing = true;
                Console.WriteLine("Passed library, control bar, test pet, hide/show and close checks.");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr handle, out WindowRect rect);

    static void CheckTaskbar(Desktop desk, Pet pet)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(pet).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(handle);
        var units = PresentationSource.FromVisual(pet)!.CompositionTarget.TransformFromDevice;
        var bottomRight = units.Transform(new Point(screen.Bounds.Right, screen.Bounds.Bottom));
        var topLeft = units.Transform(new Point(screen.Bounds.Left, screen.Bounds.Top));
        desk.Options.LimitToMonitor = false;
        desk.Options.Snap = true;
        var size = PresentationSource.FromVisual(pet)!.CompositionTarget.TransformToDevice.Transform(new Vector(pet.Width, pet.Height));
        foreach (var origin in new[] {
            new Point(screen.Bounds.Left - size.X / 2, screen.Bounds.Top - size.Y / 2),
            new Point(screen.Bounds.Right - size.X / 2, screen.Bounds.Bottom - size.Y / 2) })
        {
            Native.Move(handle, origin);
            pet.Snap(true);
            pet.ResizePet();
            pet.Snap(false);
            if (!GetWindowRect(handle, out var outside) ||
                Math.Abs(outside.Left - origin.X) > 2 || Math.Abs(outside.Top - origin.Y) > 2)
                throw new Exception("Pet was forced back inside the monitor");
            var saved = pet.Position();
            var copy = new Pet(desk, pet.Entry, new Sample(), saved.Model, saved) { Opacity = 0 };
            desk.Pets.Add(copy); copy.Show(); copy.Snap(false);
            var restored = copy.Position();
            if (Math.Abs(restored.X - saved.X) > 2 || Math.Abs(restored.Y - saved.Y) > 2)
                throw new Exception("Offscreen placement lost on restore");
            copy.Close();
        }
        Native.Move(handle, new Point(-200, -200));
        pet.Recover();
        if (!SystemParameters.WorkArea.Contains(new Rect(pet.Left, pet.Top, pet.Width, pet.Height)))
            throw new Exception("Recovery failed");
        Console.WriteLine("Passed free movement across four edges, resize, restore and recovery.");
        desk.Options.LimitToMonitor = true;
        foreach (bool overlap in new[] { true, false })
        {
            desk.Options.OverlapTaskbar = overlap;
            var area = overlap ? screen.Bounds : screen.WorkingArea;
            var min = units.Transform(new Point(area.Left, area.Top));
            var max = units.Transform(new Point(area.Right, area.Bottom));
            pet.Left = topLeft.X; pet.Top = topLeft.Y;
            pet.Snap(true);
            if (Math.Abs(pet.Left - min.X) > 1 || Math.Abs(pet.Top - min.Y) > 1)
                throw new Exception("Incorrect left or top taskbar boundary");
            pet.Left = bottomRight.X - pet.Width; pet.Top = bottomRight.Y - pet.Height;
            pet.Snap(false);
            if (Math.Abs(pet.Left + pet.Width - max.X) > 1 || Math.Abs(pet.Top + pet.Height - max.Y) > 1)
                throw new Exception($"Incorrect right or bottom taskbar boundary. Overlap {overlap}, expected {max}, actual {pet.Left + pet.Width},{pet.Top + pet.Height}");
            if (!GetWindowRect(handle, out var frame) || Math.Abs(frame.Right - area.Right) > 2 || Math.Abs(frame.Bottom - area.Bottom) > 2)
                throw new Exception($"Native window did not reach the edge. Expected {area.Bottom}, actual {frame.Bottom}");
        }
        Console.WriteLine($"Taskbar checks passed. Monitor height {screen.Bounds.Height}, work area height {screen.WorkingArea.Height}.");
        desk.Options.LimitToMonitor = false;
    }
}
