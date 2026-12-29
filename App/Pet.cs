using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenFamiliars;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] struct RectI { public int L, T, R, B; }
    [DllImport("user32")] internal static extern bool RegisterHotKey(IntPtr w, int id, uint mods, uint key);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(IntPtr w, int id);
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr w, out RectI rect);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
    internal static void Move(IntPtr hwnd, Point origin)
    {
        const uint noSize = 1, noZOrder = 4, noActivate = 16;
        SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(origin.X), (int)Math.Round(origin.Y),
            0, 0, noSize | noZOrder | noActivate);
    }
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr w, int index);
    [DllImport("user32")] static extern int SetWindowLongW(IntPtr w, int index, int value);
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern IntPtr GetDesktopWindow();
    internal static void Passive(IntPtr hwnd, bool through)
    {
        int style = GetWindowLongW(hwnd, -20) | 0x08000080; // NOACTIVATE | TOOLWINDOW
        SetWindowLongW(hwnd, -20, through ? style | 32 : style & ~32);
    }
    public static bool Fullscreen()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || hwnd == GetDesktopWindow() || !GetWindowRect(hwnd, out var r)) return false;
        GetWindowThreadProcessId(hwnd, out var pid); if (pid == Environment.ProcessId) return false;
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        return r.L <= screen.Left && r.T <= screen.Top && r.R >= screen.Right && r.B >= screen.Bottom;
    }
}

sealed class Pet : Window
{
    readonly Desktop desk;
    // Windows excludes NOACTIVATE overlays from IVirtualDesktopManager. Give
    // each pet its own non-interactive owner so it can move independently.
    readonly Window anchor = new()
    {
        Width = 1, Height = 1, ShowInTaskbar = false, ShowActivated = false,
        Opacity = 0, Focusable = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize
    };
    IntPtr AnchorHandle => new WindowInteropHelper(anchor).Handle;
    Player player;
    bool switching;
    readonly string model;
    readonly Image image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = new Point(.5, .5) };
    WriteableBitmap bitmap;
    readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    string clip;
    double speed = 1, scale = .65, time;
    bool paused, locked, through, flip, busy, closed;
    long last;
    IntPtr Handle => new WindowInteropHelper(this).Handle;
    public Entry Entry { get; }
    public Pet(Desktop owner, Entry entry, Player scene, string variant, Placement? saved)
    {
        desk = owner; player = scene; model = variant; Entry = entry;
        Title = entry.Label; WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Background = Brushes.Transparent; Focusable = false;
        Topmost = saved?.Top ?? true;
        clip = saved != null && scene.Animations.ContainsKey(saved.Clip) ? saved.Clip : scene.DefaultClip;
        if (saved != null)
        {
            scale = Math.Clamp(saved.Scale, .15, 3); speed = Math.Clamp(saved.Speed, .1, 4);
            locked = saved.Locked; through = saved.Through; flip = saved.Flip; paused = saved.Paused;
            time = saved.Playhead;
        }
        Left = saved?.X ?? SystemParameters.WorkArea.Right - 360 - (desk.Pets.Count % 5) * 65;
        Top = saved?.Y ?? SystemParameters.WorkArea.Bottom - 360;
        bitmap = new(scene.W, scene.H, 96, 96, PixelFormats.Pbgra32, null);
        image.Source = bitmap; Content = image; Display(); ResizePet(false);
        anchor.Show();
        Owner = anchor;
        SourceInitialized += (_, _) => Native.Passive(Handle, through);
        // Keep the grabbed point under the pointer even when the top of a pet
        // crosses a monitor boundary. The shell's title-bar move loop can push it back.
        Vector? grab = null;
        MouseLeftButtonDown += (_, e) =>
        {
            if (!Over(e.GetPosition(image))) return;
            e.Handled = true;
            if (e.ClickCount == 2) { paused = !paused; desk.Changed(); return; }
            if (!locked && e.LeftButton == MouseButtonState.Pressed && CaptureMouse())
                grab = PointToScreen(e.GetPosition(this)) - PointToScreen(new Point());
        };
        MouseMove += (_, e) =>
        {
            if (grab is not Vector offset || !IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed) { ReleaseMouseCapture(); return; }
            Native.Move(Handle, PointToScreen(e.GetPosition(this)) - offset);
            e.Handled = true;
        };
        MouseLeftButtonUp += (_, _) => { if (grab != null) ReleaseMouseCapture(); };
        LostMouseCapture += (_, _) =>
        {
            if (grab == null) return;
            grab = null;
            if (!closed) { Snap(true); desk.Changed(); }
        };
        MouseWheel += (_, e) =>
        {
            if (!Over(e.GetPosition(image))) return;
            double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) speed = Math.Clamp(speed * factor, .1, 4);
            else { scale = Math.Clamp(scale * factor, .15, 3); ResizePet(true); }
            desk.Changed();
            e.Handled = true;
        };
        MouseRightButtonUp += (_, e) => { if (Over(e.GetPosition(image))) { Menu(); e.Handled = true; } };
        timer.Tick += (_, _) => Tick();
        timer.Interval = TimeSpan.FromMilliseconds(33); timer.Start();
        Closing += (_, _) => { if (!desk.Closing) desk.Remember(Position()); };
        bool anchorClosing = false;
        anchor.Closing += (_, _) => anchorClosing = true;
        Closed += (_, _) =>
        {
            closed = true; timer.Stop(); desk.Pets.Remove(this); desk.Changed();
            if (!desk.Closing && !anchorClosing) anchor.Close();
        };
    }
    bool Over(Point pos)
    {
        int x = (int)(pos.X * bitmap.PixelWidth / ActualWidth), y = (int)(pos.Y * bitmap.PixelHeight / ActualHeight);
        if (through || x < 0 || y < 0 || x >= bitmap.PixelWidth || y >= bitmap.PixelHeight) return false;
        // Read the displayed frame. The next one may already be rendering.
        byte[] pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[3] > 8;
    }
    public Placement Position() => new(Entry.Key, model, clip, Left, Top, scale, speed, flip, locked, through,
        Topmost, paused, VirtualDesktops.Read(AnchorHandle), time, player is InstalledPlayer);
    Guid observedDesktop;
    public void RestoreDesktop(Guid id)
    {
        VirtualDesktops.Move(AnchorHandle, id);
        observedDesktop = VirtualDesktops.Read(AnchorHandle);
    }
    public void CheckDesktop()
    {
        Guid current = VirtualDesktops.Read(AnchorHandle);
        if (current == Guid.Empty || current == observedDesktop) return;
        observedDesktop = current;
        desk.Changed();
    }
    public void Recover()
    {
        RestoreDesktop(VirtualDesktops.Read(Native.GetForegroundWindow()));
        through = false; locked = false; Native.Passive(Handle, false);
        var area = SystemParameters.WorkArea;
        int index = Math.Max(0, desk.Pets.IndexOf(this));
        // Center oversized pets and keep the rest wholly in the primary work area.
        double Place(double space, double size, double offset) =>
            size > space ? (space - size) / 2 : Math.Min(offset, space - size);
        Left = area.Left + Place(area.Width, Width, 60 + index % 12 * 32);
        Top = area.Top + Place(area.Height, Height, 80 + index / 12 % 8 * 32);
    }
    public void Snap(bool magnet)
    {
        if (!desk.Options.LimitToMonitor) return;
        var actual = PresentationSource.FromVisual(this); if (actual == null) return;
        var matrix = actual.CompositionTarget.TransformFromDevice;
        // WorkingArea reserves space for the taskbar, including side-docked bars.
        // Use the same bounds for dragging, resizing and restoring a layout.
        var screen = System.Windows.Forms.Screen.FromHandle(Handle);
        var monitor = desk.Options.OverlapTaskbar ? screen.Bounds : screen.WorkingArea;
        var a = matrix.Transform(new Point(monitor.Left, monitor.Top));
        var b = matrix.Transform(new Point(monitor.Right, monitor.Bottom));
        double Edge(double pos, double min, double max)
        {
            if (magnet && desk.Options.Snap) { if (Math.Abs(pos - min) < 18) return min; if (Math.Abs(pos - max) < 18) return max; }
            return Math.Clamp(pos, min, Math.Max(min, max));
        }
        Left = Edge(Left, a.X, b.X - Width); Top = Edge(Top, a.Y, b.Y - Height);
    }
    public void ResizePet(bool center = true)
    {
        double multiplier = Math.Clamp(scale * desk.Options.Scale, .12, 3.5);
        if (center) { Left += (Width - player.W * multiplier) / 2; Top += Height - player.H * multiplier; }
        Width = player.W * multiplier; Height = player.H * multiplier;
        image.RenderTransform = new ScaleTransform(flip ? -1 : 1, 1);
        if (center) Snap(false);
    }
    void Display()
    {
        if (bitmap.PixelWidth != player.PixelWidth || bitmap.PixelHeight != player.PixelHeight)
        {
            bitmap = new(player.PixelWidth, player.PixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            image.Source = bitmap;
        }
        bitmap.WritePixels(new(0, 0, player.PixelWidth, player.PixelHeight), player.Frame, player.PixelWidth * 4, 0);
    }
    double lastRatio = 1;
    async void Tick()
    {
        long now = Stopwatch.GetTimestamp(); double dt = last == 0 ? 0 : Stopwatch.GetElapsedTime(last, now).TotalSeconds; last = now;
        if (!IsVisible) return;
        double ratio = Width / player.W * VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (desk.Paused || paused)
        {
            if (Math.Abs(lastRatio - ratio) < .001) return;
        }
        else time = (time + dt * speed * desk.Options.Speed) % Math.Max(.01, player.Animations[clip]);
        if (busy) return;
        busy = true;
        try
        {
            string next = clip; double frame = time;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(30 + desk.Pets.Count * 4, 34, 100));
            lastRatio = ratio;
            var current = player;
            await Task.Run(() => { current.SetDetail(ratio); current.Paint(next, frame); });
            if (!closed && current == player) Display();
        }
        catch (Exception) { paused = true; }
        finally { busy = false; }
    }
    internal async Task SwitchRenderer()
    {
        if (closed || switching || Bundle.RequiresNative(model)) return;
        switching = true;
        try
        {
            bool native = player is not InstalledPlayer;
            var data = await desk.Load(Entry, model, clip: clip, time: time, native: native, strict: true);
            if (closed) return;
            player = data.Scene;
            if (!player.Animations.ContainsKey(clip)) { clip = player.DefaultClip; time = 0; }
            lastRatio = 1;
            Display();
            ResizePet(false);
            Snap(false);
            desk.ChooseRenderer(Entry, model, native);
        }
        catch (Exception error) { if (!closed) desk.RenderError(error); }
        finally { switching = false; }
    }
    void Menu()
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string name, Action click, bool check = false, ItemsControl? parent = null)
        {
            var item = new MenuItem { Header = new TextBlock { Text = name }, IsChecked = check };
            item.Click += (_, _) => { click(); desk.Changed(); }; (parent ?? menu).Items.Add(item); return item;
        }
        Item(model, () => { }).IsEnabled = false;
        Item(paused ? "Play" : "Pause", () => paused = !paused);
        var render = Item("Native render", () => _ = SwitchRenderer(), player is InstalledPlayer);
        render.IsEnabled = !switching && !Bundle.RequiresNative(model);
        ToolTipService.SetShowOnDisabled(render, true);
        render.ToolTip = Bundle.RequiresNative(model) ? "Binary animations require the installed Spine runtime."
            : "Use the installed game's Spine runtime for poses.";
        if (player.Animations.Count > 1)
        {
            var clips = new MenuItem { Header = "Animation" }; menu.Items.Add(clips);
            foreach (var c in player.Animations.Keys) Item(c, () => { clip = c; time = 0; paused = false; }, clip == c, clips);
        }
        var sizes = new MenuItem { Header = "Size" }; var speeds = new MenuItem { Header = "Speed" }; menu.Items.Add(sizes); menu.Items.Add(speeds);
        foreach (double value in new[] { .25, .5, .75, 1, 1.25, 1.5, 2, 3 })
        {
            Item($"{value:P0}", () => { scale = value; ResizePet(); }, Math.Abs(scale - value) < .01, sizes);
            Item($"{value:0.##}×", () => speed = value, Math.Abs(speed - value) < .01, speeds);
        }
        Item("Mirror", () => { flip = !flip; ResizePet(); }, flip);
        Item("Always on top", () => Topmost = !Topmost, Topmost);
        Item("Lock position", () => locked = !locked, locked);
        Item("Click through · recover from tray", () => { through = true; Native.Passive(Handle, true); });
        menu.Items.Add(new Separator());
        Item("Add another…", () => desk.Browse());
        Item("Replace or change skin…", () => desk.Browse(this));
        Item("Duplicate", () => _ = desk.Add(Entry, Position() with { X = Left + 36, Y = Top + 36, Through = false }));
        Item("Random character", () => _ = desk.Shuffle(this));
        Item("Control bar", desk.ToggleBar, desk.Options.ControlBar);
        Item("Hide all", desk.ToggleHide);
        menu.Items.Add(new Separator());
        Item("Close this pet", Close); Item("Exit ScreenFamiliars", desk.Exit);
        menu.IsOpen = true;
    }
}
