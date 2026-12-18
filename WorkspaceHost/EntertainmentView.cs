using System.Windows;
using System.Windows.Controls;

namespace WorkspaceHost;

public sealed class EntertainmentTile
{
    public MusicTile Music { get; set; } = new();
    public MovieTile Movie { get; set; } = new();
    public int SelectedTab { get; set; }
    public Assignment? PictureInPicture { get; set; }
}

internal sealed class EntertainmentView : Grid, IDisposable
{
    readonly MusicTileView music;
    readonly MovieTileView movie;
    readonly TextBlock hint;
    readonly WindowSurface surface;
    readonly TabControl tabs = new() { Height = 28 };
    readonly EntertainmentTile settings;
    public EntertainmentView(EntertainmentTile settings, WindowSurface surface)
    {
        this.settings = settings;
        this.surface = surface;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/WorkspaceHost;component/RoostTheme.xaml", UriKind.Relative) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        RowDefinitions.Add(new RowDefinition());
        foreach (var title in new[] { "PIP", "MyTunes", "MyMovies" }) tabs.Items.Add(new TabItem { Header = title });
        Children.Add(tabs);
        music = new MusicTileView(settings.Music);
        movie = new MovieTileView(settings.Movie);
        hint = new TextBlock { Text = "Open Picture-in-Picture in your browser, then drag it here or assign it from Available Applications.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        foreach (var pane in new UIElement[] { hint, music, movie }) { SetRow(pane, 1); Children.Add(pane); }
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) { settings.SelectedTab = tabs.SelectedIndex; RefreshPane(); } };
        tabs.SelectedIndex = settings.SelectedTab;
        RefreshPane();
    }
    internal void Select(int index) => tabs.SelectedIndex = index;
    internal void RefreshPane()
    {
        hint.Visibility = tabs.SelectedIndex == 0 && surface.Lease == null ? Visibility.Visible : Visibility.Hidden;
        surface.Visibility = tabs.SelectedIndex == 0 && surface.Lease != null ? Visibility.Visible : Visibility.Hidden;
        music.Visibility = tabs.SelectedIndex == 1 ? Visibility.Visible : Visibility.Hidden;
        movie.Visibility = tabs.SelectedIndex == 2 ? Visibility.Visible : Visibility.Hidden;
    }
    public void Dispose() { movie.Dispose(); music.Dispose(); }
}
