using System.IO;
using System.Text.Json;

namespace WorkspaceHost;
public sealed class Assignment
{
    public bool ExplicitTool { get; set; }
    public string ProcessName { get; set; } = "";
    public string Title { get; set; } = "";
    public DefaultToolKind? DefaultTool
    {
        get; set;
    }
}

public sealed class PaneProfile
{
    public bool EnableTabs { get; set; }
    public List<int> TabOrder { get; set; } = new();
    public int SelectedTab { get; set; }
}

public sealed class PanelProfile
{
    public string Name { get; set; } = "Panel";
    public int Columns { get; set; } = 2;
    public int Rows { get; set; } = 3;
    public bool EnableResizeDividers { get; set; }
    public bool EnableTabs { get; set; }
    public List<int> TabOrder { get; set; } = new() { 0 };
    public int SelectedTab { get; set; }
    public List<PaneProfile> Panes { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public int Capacity => Panes.Count > 0 ? Panes.SelectMany(p => p.TabOrder).DefaultIfEmpty(-1).Max() + 1 : EnableTabs ? 5 : Columns * Rows;

    // Slot IDs remain stable while a pane gains tabs or the grid changes.
    public void EnsurePanes()
    {
        if (Panes.Count > 0) return;
        if (EnableTabs)
            Panes.Add(new PaneProfile { EnableTabs = true, TabOrder = TabOrder.ToList(), SelectedTab = SelectedTab });
        while (Panes.Count < Columns * Rows) AddPane();
        SyncTabSummary();
    }

    public void AddPane()
    {
        int slot = NextSlot();
        Panes.Add(new PaneProfile { TabOrder = new() { slot }, SelectedTab = slot });
    }

    public int NextSlot() => Enumerable.Range(0, 180).First(i => !Panes.SelectMany(p => p.TabOrder).Contains(i));

    public void SyncTabSummary()
    {
        EnableTabs = Panes.Any(p => p.EnableTabs);
        if (Panes.Count == 0) return;
        TabOrder = Panes[0].TabOrder.ToList();
        SelectedTab = Panes[0].SelectedTab;
    }

    public int PaneIndex(int slot) => Panes.FindIndex(p => p.TabOrder.Contains(slot));
    public bool IsSelectedSlot(int slot) => Panes.Count == 0 ? !EnableTabs || slot == SelectedTab :
        Panes.Any(p => p.SelectedTab == slot);
    public List<double> ColumnProportions { get; set; } = new();
    public List<double> RowProportions { get; set; } = new();
    public double Weight { get; set; } = 2;
    // Fractions of the available workspace; null X imports an older column layout.
    public double? X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 0.5;
    public double Height { get; set; } = 0.65;
    public Dictionary<int, Assignment> Assignments { get; set; } = new();
    public Dictionary<int, TeamTimer> Timers { get; set; } = new();
    public Dictionary<int, AuthenticatorTile> Authenticators { get; set; } = new();
    public Dictionary<int, ChatTile> Chats { get; set; } = new();
    public Dictionary<int, CalculatorTile> Calculators { get; set; } = new();
    public Dictionary<int, MovieTile> Movies { get; set; } = new();
    public Dictionary<int, MusicTile> Music { get; set; } = new();
    public Dictionary<int, BrowserTile> Browsers { get; set; } = new();
    public Dictionary<int, EntertainmentTile> Entertainment { get; set; } = new();
}

public sealed class Profile
{
    public string Name { get; set; } = "Untitled workspace";
    // Retain the persisted key so existing opt-out settings survive the rename.
    [System.Text.Json.Serialization.JsonPropertyName("UseOmni")]
    public bool UseRoost { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseTaskManager
    {
        get; set;
    } // Legacy JSON; no longer an automatic tool.
    public bool UseGitBash { get; set; } = true;
    public List<PanelProfile> Panels { get; set; } = new();

    public static Profile Classic() => new()
    {
        Panels = new()
        {
            new() { Name = "Players", Columns = 2, Rows = 3, Weight = 2 },
            new() { Name = "Tools", Columns = 1, Rows = 3, Weight = 1 }
        }
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Panels is null || Panels.Count > 6)
            throw new InvalidDataException("A profile needs a name and 0-6 panels.");
        foreach (var p in Panels)
        {
            if (p == null || p.Columns is < 1 or > 6 || p.Rows is < 1 or > 6 || p.Panes == null)
                throw new InvalidDataException("Invalid panel dimensions or panes.");
            if (p.Panes.Count == 0 && (p.TabOrder == null || p.TabOrder.Count is < 1 or > 5 ||
                p.TabOrder.Distinct().Count() != p.TabOrder.Count || p.TabOrder.Any(i => i is < 0 or > 4) ||
                (p.EnableTabs && !p.TabOrder.Contains(p.SelectedTab))))
                throw new InvalidDataException("Invalid panel tabs.");
            if (p.Panes.Count == 0) p.EnsurePanes(); // Import legacy grid/panel-wide tabs.
            if (p.Panes.Count != p.Columns * p.Rows || p.Panes.Any(pane => pane == null || pane.TabOrder == null ||
                pane.TabOrder.Count is < 1 or > 5 || !pane.TabOrder.Contains(pane.SelectedTab)) ||
                p.Panes.SelectMany(pane => pane.TabOrder).Any(slot => slot is < 0 or >= 180) ||
                p.Panes.SelectMany(pane => pane.TabOrder).Distinct().Count() != p.Panes.Sum(pane => pane.TabOrder.Count))
                throw new InvalidDataException("Invalid split pane tabs.");
            p.SyncTabSummary();
            if (p != null && (p.ColumnProportions == null || p.RowProportions == null ||
                (p.ColumnProportions.Count != 0 && p.ColumnProportions.Count != p.Columns) ||
                (p.RowProportions.Count != 0 && p.RowProportions.Count != p.Rows) ||
                p.ColumnProportions.Concat(p.RowProportions).Any(v => !double.IsFinite(v) || v < 0.001 || v > 1000)))
                throw new InvalidDataException("Invalid panel divider proportions.");
            if (p == null || p.Assignments == null || p.Timers == null || p.Browsers == null || p.Music == null || p.Movies == null || p.Chats == null || p.Authenticators == null)
                throw new InvalidDataException("Invalid panel settings.");
            if (p.Assignments.Keys.Concat(p.Timers.Keys).Concat(p.Browsers.Keys)
                .Concat(p.Music.Keys).Concat(p.Movies.Keys).Concat(p.Chats.Keys).Concat(p.Authenticators.Keys)
                .Concat(p.Calculators?.Keys ?? Enumerable.Empty<int>()).Concat(p.Entertainment?.Keys ?? Enumerable.Empty<int>())
                .Any(i => p.PaneIndex(i) < 0))
                throw new InvalidDataException("Panel contents must belong to an existing pane tab.");
            // Legacy external-tool marker: retain the window as an ordinary assignment.
            foreach (var assignment in p.Assignments.Values.Where(a => a != null && (int?)a.DefaultTool == 3))
            {
                assignment.DefaultTool = null;
                assignment.ExplicitTool = false;
            }
            if (p.Entertainment == null || p.Entertainment.Any(e => e.Key < 0 || e.Key >= p.Capacity || e.Value == null ||
                p.Assignments.ContainsKey(e.Key) || p.Timers.ContainsKey(e.Key) || p.Browsers.ContainsKey(e.Key) ||
                p.Music.ContainsKey(e.Key) || p.Movies.ContainsKey(e.Key) || p.Chats.ContainsKey(e.Key) || p.Authenticators.ContainsKey(e.Key)))
                throw new InvalidDataException("Invalid or overlapping entertainment tile.");
            foreach (var entertainment in p.Entertainment.Values)
            {
                if (entertainment.SelectedTab is < 0 or > 2 || entertainment.Music == null || entertainment.Movie == null)
                    throw new InvalidDataException("Invalid entertainment settings.");
                entertainment.Music.Validate(); entertainment.Movie.Validate();
            }
            if (p is null || p.Columns is < 1 or > 6 || p.Rows is < 1 or > 6 || !double.IsFinite(p.Weight) || p.Weight <= 0 || p.Assignments is null || p.Assignments.Any(a => a.Key < 0 || a.Key >= p.Capacity || a.Value is null || (a.Value.ExplicitTool && a.Value.DefaultTool is not (DefaultToolKind.Roost or DefaultToolKind.GitBash)) || string.IsNullOrEmpty(a.Value.ProcessName) || string.IsNullOrEmpty(a.Value.Title) || (a.Value.DefaultTool is { } tool && !Enum.IsDefined(tool))))
                throw new InvalidDataException("Invalid panel dimensions or window assignment.");
            if (string.IsNullOrWhiteSpace(p.Name) || (p.X is { } x && (!double.IsFinite(x) || x < 0 || x > 1)) ||
                !double.IsFinite(p.Y) || p.Y < 0 || p.Y > 1 || !double.IsFinite(p.Width) || p.Width <= 0 || p.Width > 1 ||
                !double.IsFinite(p.Height) || p.Height <= 0 || p.Height > 1)
                throw new InvalidDataException("Invalid panel name or position.");
            if (p.Timers == null || p.Timers.Any(t => t.Key < 0 || t.Key >= p.Capacity || t.Value == null || p.Assignments.ContainsKey(t.Key)))
                throw new InvalidDataException("Invalid team timer tile.");
            foreach (var timer in p.Timers.Values) timer.Validate();
            if (p.Browsers == null || p.Browsers.Any(b => b.Key < 0 || b.Key >= p.Capacity || b.Value == null ||
                p.Assignments.ContainsKey(b.Key) || p.Timers.ContainsKey(b.Key)))
                throw new InvalidDataException("Invalid or overlapping browser tile.");
            foreach (var browser in p.Browsers.Values) browser.Validate();
            if (p.Music == null || p.Music.Any(m => m.Key < 0 || m.Key >= p.Capacity || m.Value == null || p.Assignments.ContainsKey(m.Key) || p.Timers.ContainsKey(m.Key) || p.Browsers.ContainsKey(m.Key)))
                throw new InvalidDataException("Invalid or overlapping music tile.");
            foreach (var music in p.Music.Values) music.Validate();
            if (p.Chats == null || p.Chats.Any(c => c.Key < 0 || c.Key >= p.Capacity || c.Value == null ||
                p.Assignments.ContainsKey(c.Key) || p.Timers.ContainsKey(c.Key) || p.Browsers.ContainsKey(c.Key) || p.Music.ContainsKey(c.Key)))
                throw new InvalidDataException("Invalid or overlapping chat tile.");
            foreach (var chat in p.Chats.Values) chat.Validate();
            if (p.Authenticators == null || p.Authenticators.Any(a => a.Key < 0 || a.Key >= p.Capacity || a.Value == null ||
                p.Assignments.ContainsKey(a.Key) || p.Timers.ContainsKey(a.Key) || p.Browsers.ContainsKey(a.Key) || p.Music.ContainsKey(a.Key) || p.Chats.ContainsKey(a.Key)))
                throw new InvalidDataException("Invalid or overlapping authenticator tile.");
            if (p.Movies == null || p.Movies.Any(m => m.Key < 0 || m.Key >= p.Capacity || m.Value == null ||
                p.Assignments.ContainsKey(m.Key) || p.Timers.ContainsKey(m.Key) || p.Browsers.ContainsKey(m.Key) || p.Music.ContainsKey(m.Key) || p.Chats.ContainsKey(m.Key) || p.Authenticators.ContainsKey(m.Key)))
                throw new InvalidDataException("Invalid or overlapping movie tile.");
            foreach (var movie in p.Movies.Values) movie.Validate();
            if (p.Calculators == null || p.Calculators.Any(c => c.Key < 0 || c.Key >= p.Capacity || c.Value == null ||
                p.Assignments.ContainsKey(c.Key) || p.Timers.ContainsKey(c.Key) || p.Browsers.ContainsKey(c.Key) ||
                p.Music.ContainsKey(c.Key) || p.Movies.ContainsKey(c.Key) || p.Chats.ContainsKey(c.Key) ||
                p.Authenticators.ContainsKey(c.Key) || p.Entertainment.ContainsKey(c.Key)))
                throw new InvalidDataException("Invalid or overlapping calculator tile.");
            foreach (var calculator in p.Calculators.Values) calculator.Validate();
        }
    }
}

public static class Profiles
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Stallworth", "WorkspaceHost", "Profiles");

    public static void Save(string path, Profile profile)
    {
        profile.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
    }

    public static Profile Load(string path)
    {
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty profile.");
        p.Validate();
        p.UseTaskManager = false;
        foreach (var panel in p.Panels)
        {
            foreach (var slot in panel.Assignments.Where(a => a.Value.DefaultTool == DefaultToolKind.TaskManager).Select(a => a.Key).ToArray())
                panel.Assignments.Remove(slot);
        }
        return p;
    }
}
