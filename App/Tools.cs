using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ScreenFamiliars;

static class Tools
{
    static Window Panel(string title, UIElement body, Window? parent = null) => new()
    {
        Title = title,
        Owner = parent,
        ShowInTaskbar = false,
        SizeToContent = SizeToContent.WidthAndHeight,
        ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = parent == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        Background = new SolidColorBrush(Color.FromRgb(247, 246, 240)),
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = 14,
        Content = new Border { Padding = new Thickness(14), Child = body }
    };
    static StackPanel Row(StackPanel body)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(row); return row;
    }
    static void Label(StackPanel row, string title) => row.Children.Add(new TextBlock { Text = title, Margin = new Thickness(5), VerticalAlignment = VerticalAlignment.Center });
    static void ActionButton(StackPanel row, string text, Action run)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(11, 6, 11, 6),
            Margin = new Thickness(3),
            Background = new SolidColorBrush(Color.FromRgb(21, 76, 78)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        button.Click += (_, _) => run(); row.Children.Add(button);
    }
    internal static Window Bar(Desktop desk)
    {
        var body = new StackPanel();
        var win = Panel("ScreenFamiliars  /  All pets", body); win.Topmost = true; win.ShowActivated = false;
        var row = Row(body);
        ActionButton(row, "Pause", () => desk.Paused = true); ActionButton(row, "Play", () => desk.Paused = false);
        void Range(string title, double min, double max, double value, Action<double> changed)
        {
            Label(row, title);
            var control = new Slider { Minimum = min, Maximum = max, Value = value, Width = 105, VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { Text = value.ToString("P0"), Width = 52, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
            control.ValueChanged += (_, _) => { changed(control.Value); text.Text = control.Value.ToString("P0"); desk.Changed(); };
            row.Children.Add(control); row.Children.Add(text);
        }
        Range("Speed", .1, 4, desk.Options.Speed, v => desk.Options.Speed = v);
        Range("Size", .2, 3, desk.Options.Scale, v => { desk.Options.Scale = v; foreach (var pet in desk.Pets) pet.ResizePet(); });
        ActionButton(row, "Library", () => desk.Browse());
        return win;
    }
    internal static void Layouts(Desktop desk, Window parent)
    {
        var groups = desk.Options.Groups;
        var body = new StackPanel();
        var win = Panel("Layouts", body, parent);
        Label(body, "Save or restore a group of desktop pets");
        var list = new ListBox { Height = 165, Margin = new Thickness(4) };
        var name = new TextBox { Margin = new Thickness(4), Padding = new Thickness(5), MaxLength = 60 };
        body.Children.Add(list); body.Children.Add(name);
        void Update() { list.ItemsSource = groups.Keys.Order().ToArray(); desk.Save(); }
        list.ItemsSource = groups.Keys.Order().ToArray();
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is string key) name.Text = key; };
        var row = Row(body);
        ActionButton(row, "Save current", () =>
        {
            var key = name.Text.Trim();
            if (key == "" || desk.Pets.Count == 0) { MessageBox.Show(win, "Float a pet and enter a layout name first."); return; }
            if (groups.ContainsKey(key) && MessageBox.Show(win, "Replace this layout?", key, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            groups[key] = desk.Layout(); Update(); list.SelectedItem = key;
        });
        ActionButton(row, "Restore", async () => { if (list.SelectedItem is string key) { win.Close(); await desk.Restore(groups[key]); desk.Save(); } });
        ActionButton(row, "Delete", () =>
        {
            if (list.SelectedItem is string key && MessageBox.Show(win, "Delete this layout?", key, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                groups.Remove(key); Update(); name.Clear();
            }
        });
        ActionButton(row, "Add random", async () => { win.Close(); await desk.Shuffle(null); desk.Save(); });
        win.ShowDialog();
    }
    internal static void SettingsDialog(Desktop desk, Window parent)
    {
        if (!parent.IsVisible) return;
        var opt = desk.Options;
        var body = new StackPanel();
        var win = Panel("ScreenFamiliars  /  Settings", body, parent);
        CheckBox Option(string title, bool value)
        {
            var box = new CheckBox { Content = title, IsChecked = value, Margin = new Thickness(6) };
            body.Children.Add(box); return box;
        }
        var fullscreen = Option("Hide pets and control bar over fullscreen apps", opt.HideFullscreen);
        var limit = Option("Keep each pet on one monitor", opt.LimitToMonitor);
        var snap = Option("Snap to screen edges", opt.Snap);
        var overlap = Option("Allow pets to overlap the taskbar", opt.OverlapTaskbar);
        snap.Margin = overlap.Margin = new Thickness(28, 3, 6, 3);
        void UpdateBounds() => snap.IsEnabled = overlap.IsEnabled = limit.IsChecked == true;
        limit.Click += (_, _) => UpdateBounds();
        UpdateBounds();
        var remember = Option("Remember pets and their positions as I make changes", opt.SaveLayout);
        var restore = Option("Restore the previous layout on launch", opt.Restore);
        var row = Row(body);
        Label(row, "Rotate a pet among favorites (or all if none) every");
        var minutes = new TextBox { Text = opt.RotateMinutes.ToString(), Width = 56, Margin = new Thickness(5) };
        row.Children.Add(minutes); Label(row, "minutes · 0 disables");
        Label(body, "Game folders   /   Leave blank for automatic Steam discovery");
        var changes = new List<Action>();
        foreach (var game in Game.All)
        {
            Label(body, game.Title);
            var line = Row(body);
            var path = new TextBox { Text = opt.Folders.GetValueOrDefault(game.Id, ""), Width = 370, Padding = new Thickness(4), Margin = new Thickness(4) };
            line.Children.Add(path);
            ActionButton(line, "Browse", () =>
            {
                var dialog = new OpenFolderDialog { Title = game.Title };
                if (dialog.ShowDialog(win) == true) path.Text = dialog.FolderName;
            });
            var profile = new ComboBox { Width = 160, Margin = new Thickness(4) };
            if (!desk.All)
            {
                try { profile.ItemsSource = game.SaveFiles().Select(Path.GetFileName).ToList(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { profile.IsEnabled = false; }
                profile.SelectedItem = opt.Profiles.GetValueOrDefault(game.Id);
                if (profile.Items.Count == 1) profile.SelectedIndex = 0;
                profile.ToolTip = "Local save"; line.Children.Add(profile);
            }
            changes.Add(() =>
            {
                opt.Folders[game.Id] = path.Text.Trim().Trim('"');
                if (profile.SelectedItem is string selected) opt.Profiles[game.Id] = selected;
            });
        }
        var buttons = Row(body);
        ActionButton(buttons, "Save and refresh", () =>
        {
            if (!int.TryParse(minutes.Text, out int time) || time is < 0 or > 10080) { MessageBox.Show(win, "Enter 0 to 10080 minutes."); return; }
            foreach (var change in changes) change();
            opt.RotateMinutes = time; opt.Snap = snap.IsChecked == true; opt.HideFullscreen = fullscreen.IsChecked == true;
            opt.LimitToMonitor = limit.IsChecked == true;
            opt.OverlapTaskbar = overlap.IsChecked == true;
            foreach (var pet in desk.Pets) pet.Snap(false);
            opt.SaveLayout = remember.IsChecked == true; opt.Restore = restore.IsChecked == true;
            desk.Refresh(); desk.Save(); win.Close();
        });
        ActionButton(buttons, "Cancel", win.Close);
        ActionButton(buttons, "Check for updates", desk.CheckUpdates);
        ActionButton(buttons, "Licenses", () =>
        {
            using var reader = new StreamReader(typeof(Tools).Assembly.GetManifestResourceStream("ThirdPartyNotices")!);
            var notices = new TextBox
            {
                Text = reader.ReadToEnd(), IsReadOnly = true, Width = 560, Height = 400, Padding = new Thickness(10),
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Panel("ScreenFamiliars  /  Licenses", notices, win).ShowDialog();
        });
        win.ShowDialog();
    }
}
