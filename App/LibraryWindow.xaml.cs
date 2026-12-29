using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenFamiliars;

sealed class Card(Desktop desk, Entry entry) : INotifyPropertyChanged
{
    public Entry Entry => entry;
    public string Title => entry.Name;
    public string Subtitle => entry.Label;
    readonly string search = $"{entry.Name} {entry.Label} {entry.AssetName} {Entry.DisplayName(entry.AssetName, entry.Category, entry.Id)}";
    public bool Matches(string[] terms) => terms.All(term => search.Contains(term, StringComparison.OrdinalIgnoreCase));
    public string Star => desk.Options.Favorites.Contains(entry.Key) ? "★" : "";
    public string Badge => Thumb == null ? entry.Category[..1] : "";
    public BitmapSource? Thumb { get; private set; }
    public bool Attempted;
    public void Thumbnail(BitmapSource image) { Thumb = image; Changed(); }
    public void Changed() => PropertyChanged?.Invoke(this, new(null));
    public event PropertyChangedEventHandler? PropertyChanged;
}
partial class LibraryWindow : Window
{
    readonly Desktop desk;
    List<Card> cards = [];
    CancellationTokenSource pending = new();
    Player? preview;
    bool updating;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    DateTime begin;
    double previewTime, previewRatio;
    Pet? replace;
    internal Pet? Replace { get => replace; set { replace = value; Float.Content = value == null ? "Float on desktop" : "Replace character"; } }
    public void NoShortcut() => Mode.ToolTip = "Ctrl+Alt+H is in use. Use Hide in the tray.";
    public void Message(string message) => Footer.Text = message;
    internal LibraryWindow(Desktop desktop)
    {
        desk = desktop; InitializeComponent(); Title = desk.Title;
        GameFilter.ItemsSource = new[] { "All games" }.Concat(Game.All.Select(x => x.Title));
        GameFilter.SelectedIndex = 0;
        GameFilter.SelectionChanged += (_, _) => UpdateCategories();
        CategoryFilter.SelectionChanged += CategoryChanged;
        Query.TextChanged += (_, _) => Filter();
        Stars.Click += (_, _) => Filter();
        Reload.Click += (_, _) => desk.Refresh();
        Controls.Click += (_, _) => desk.ToggleBar();
        Prefs.Click += (_, _) => Preferences();
        Manage.Click += (_, _) => Tools.Layouts(desk, this);
        Rows.SelectionChanged += (_, _) => Select();
        Rows.MouseDoubleClick += (_, _) => Launch();
        Variants.SelectionChanged += (_, _) => { if (!updating) Select(Variants.SelectedItem as string); };
        Clips.SelectionChanged += (_, _) => { begin = DateTime.UtcNow; previewTime = previewRatio = 0; };
        NativeRender.Click += async (_, _) => await ChangeRenderer();
        Float.Click += (_, _) => Launch();
        Favorite.Click += (_, _) =>
        {
            if (Rows.SelectedItem is not Card c) return;
            var favorites = desk.Options.Favorites; if (!favorites.Add(c.Entry.Key)) favorites.Remove(c.Entry.Key);
            c.Changed(); Favorite.Content = c.Star == "" ? "☆" : "★"; desk.Save();
            if (Stars.IsChecked == true) Filter();
        };
        Closing += (_, e) => { if (!desk.Closing) { e.Cancel = true; Hide(); desk.Save(); } };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { timer.Stop(); pending.Cancel(); preview = null; Preview.Source = null; } else { Select(); timer.Start(); } };
        timer.Tick += (_, _) =>
        {
            if (preview == null || Clips.SelectedItem is not string clip || WindowState == WindowState.Minimized) return;
            try
            {
                var dpi = VisualTreeHelper.GetDpi(Preview);
                double ratio = Player.DetailFor(Math.Min(Preview.ActualWidth / preview.W, Preview.ActualHeight / preview.H) * dpi.DpiScaleX);
                if (desk.Paused && ratio == previewRatio) return;
                previewRatio = ratio;
                preview.SetDetail(ratio);
                if (!desk.Paused)
                    previewTime = ((DateTime.UtcNow - begin).TotalSeconds * desk.Options.Speed) % Math.Max(.01, preview.Animations[clip]);
                preview.Paint(clip, previewTime);
                Preview.Source = preview.Snapshot();
            }
            catch (Exception e) { Unavailable(e); }
        };
    }
    public void Populate()
    {
        Mode.Text = desk.All ? "UNRESTRICTED   /   Local library" : "MY COLLECTION   /   Unlocked animations";
        cards = desk.Catalog.Items.Select(e => new Card(desk, e)).ToList();
        Message(desk.Catalog.Notices.Count == 0 ? "Drag to move   ·   Wheel to resize   ·   Shift + wheel for speed   ·   Right-click for controls" : string.Join("\n", desk.Catalog.Notices));
        UpdateCategories();
    }
    Game? SelectedGame => GameFilter.SelectedIndex > 0 ? Game.All[GameFilter.SelectedIndex - 1] : null;
    void CategoryChanged(object sender, SelectionChangedEventArgs e) => Filter();
    void UpdateCategories()
    {
        var selected = CategoryFilter.SelectedItem as string;
        var game = SelectedGame;
        var choices = cards.Where(c => game == null || c.Entry.Game == game)
            .Select(c => c.Entry.Category).Distinct().Order().Prepend("All types").ToArray();
        CategoryFilter.SelectionChanged -= CategoryChanged;
        CategoryFilter.ItemsSource = choices;
        CategoryFilter.SelectedIndex = Math.Max(0, Array.IndexOf(choices, selected));
        CategoryFilter.IsEnabled = choices.Length > 2;
        CategoryFilter.SelectionChanged += CategoryChanged;
        Filter();
    }
    void Filter()
    {
        var game = SelectedGame;
        var category = CategoryFilter.SelectedIndex > 0 ? CategoryFilter.SelectedItem as string : null;
        var terms = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var key = (Rows.SelectedItem as Card)?.Entry.Key;
        bool favorites = Stars.IsChecked == true;
        var list = cards.Where(c => (game == null || c.Entry.Game == game) &&
            (category == null || category == c.Entry.Category) &&
            (!favorites || c.Star != "") && c.Matches(terms)).ToList();
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Count.Text = list.Count == 1 ? "1 animation" : $"{list.Count} animations";
        Rows.ItemsSource = list;
        Rows.SelectedItem = list.Find(c => c.Entry.Key == key) ?? list.FirstOrDefault();
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        if (list.Count == 0) Status.Text = "No matching animations.\nTry another filter or refresh after saving.";
    }
    void OnRow(object sender, RoutedEventArgs e) => Thumbnail((FrameworkElement)sender);
    void OnRecycled(object sender, DependencyPropertyChangedEventArgs e) => Thumbnail((FrameworkElement)sender);
    async void Thumbnail(FrameworkElement row)
    {
        var card = row.DataContext as Card;
        if (card == null || card.Attempted || !row.IsVisible) return;
        await Task.Delay(200);
        if (!row.IsVisible || row.DataContext != card || card.Attempted) return;
        card.Attempted = true;
        try
        {
            var result = await desk.Load(card.Entry);
            var source = result.Scene.Snapshot();
            double scale = 48.0 / Math.Max(source.PixelWidth, source.PixelHeight);
            var image = new TransformedBitmap(source, new ScaleTransform(scale, scale)); image.Freeze();
            // A TransformedBitmap keeps its full-resolution source alive.
            var thumb = new WriteableBitmap(image);
            thumb.Freeze();
            card.Thumbnail(thumb);
        }
        catch (Exception) { /* Selecting the tile displays details. */ }
    }
    void Unavailable(Exception e)
    {
        Status.Text = "Preview unavailable\n" + e.GetBaseException().Message; preview = null; Float.IsEnabled = false; Preview.Source = null;
        NativeRender.Visibility = Visibility.Collapsed;
    }
    internal void ShowPlayer(Player scene, string model, string? clip)
    {
        preview = scene;
        previewTime = previewRatio = 0;
        Clips.ItemsSource = scene.Animations.Keys;
        Clips.Visibility = scene.Animations.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Clips.SelectedItem = clip != null && scene.Animations.ContainsKey(clip) ? clip : scene.DefaultClip;
        NativeRender.Visibility = Visibility.Visible;
        NativeRender.IsChecked = scene is InstalledPlayer;
        NativeRender.IsEnabled = !Bundle.RequiresNative(model);
        NativeRender.ToolTip = NativeRender.IsEnabled ? "Use the installed game's Spine runtime for poses."
            : "Binary animations require the installed Spine runtime.";
        Caption.ToolTip = scene.Details; Status.Text = ""; Preview.Source = scene.Snapshot();
        Float.IsEnabled = true;
    }
    async Task ChangeRenderer()
    {
        if (Rows.SelectedItem is not Card card || Variants.SelectedItem is not string model || preview == null) return;
        var token = pending.Token;
        bool native = NativeRender.IsChecked == true;
        string? clip = Clips.SelectedItem as string;
        NativeRender.IsEnabled = Float.IsEnabled = false;
        try
        {
            var data = await desk.Load(card.Entry, model, token, clip, native: native, strict: true);
            if (token.IsCancellationRequested) return;
            ShowPlayer(data.Scene, model, clip);
            desk.ChooseRenderer(card.Entry, model, native);
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || preview == null) return;
            NativeRender.IsChecked = preview is InstalledPlayer;
            NativeRender.IsEnabled = Float.IsEnabled = true;
            Message("Kept the current renderer. " + ex.GetBaseException().Message);
        }
    }
    async void Select(string? variant = null)
    {
        pending.Cancel(); pending.Dispose(); pending = new(); var token = pending.Token;
        Float.IsEnabled = false; preview = null; Preview.Source = null; Caption.Text = ""; Status.Text = "";
        updating = true; Clips.ItemsSource = null; Variants.ItemsSource = null;
        NativeRender.Visibility = Clips.Visibility = Variants.Visibility = Visibility.Collapsed; updating = false;
        Favorite.IsEnabled = Rows.SelectedItem is Card;
        if (Rows.SelectedItem is not Card c || !IsVisible) return;
        Status.Text = "Loading animation…"; Caption.Text = c.Title; Favorite.Content = c.Star == "" ? "☆" : "★";
        try
        {
            var data = await desk.Load(c.Entry, variant, token);
            if (token.IsCancellationRequested) return;
            updating = true;
            Variants.ItemsSource = data.Names; Variants.SelectedItem = data.Model;
            Variants.Visibility = data.Names.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            var prior = desk.Options.Remembered.GetValueOrDefault(c.Entry.Key);
            ShowPlayer(data.Scene, data.Model, prior?.Model == data.Model ? prior.Clip : null);
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) Unavailable(ex); }
        finally { updating = false; }
    }
    async void Launch()
    {
        if (!Float.IsEnabled || Rows.SelectedItem is not Card c || Variants.SelectedItem is not string name || Clips.SelectedItem is not string clip) return;
        Float.IsEnabled = false;
        var a = SystemParameters.WorkArea;
        var where = replace?.Position() ?? desk.Options.Remembered.GetValueOrDefault(c.Entry.Key)
            ?? new Placement(c.Entry.Key, name, clip, a.Right - 360 - 38 * (desk.Pets.Count % 6), a.Bottom - 350, .65, 1);
        var placement = where with
        {
            Key = c.Entry.Key, Model = name, Clip = clip, NativeRender = preview is InstalledPlayer,
            Playhead = where.Model == name && where.Clip == clip ? where.Playhead : 0
        };
        if (await desk.Add(c.Entry, placement, replace)) { Hide(); Replace = null; desk.Save(); }
        else Float.IsEnabled = preview != null;
    }
    public void Preferences() { if (!IsVisible) desk.Browse(); Tools.SettingsDialog(desk, this); }
}
