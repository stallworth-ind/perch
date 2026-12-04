using System.IO;
using System.Text.Json;

namespace WorkspaceHost;
public sealed class Assignment
{
    public string ProcessName { get; set; } = "";
    public string Title { get; set; } = "";
    public DefaultToolKind? DefaultTool
    {
        get; set;
    }
}

public sealed class PanelProfile
{
    public string Name { get; set; } = "Panel";
    public int Columns { get; set; } = 2;
    public int Rows { get; set; } = 3;
    public double Weight { get; set; } = 2;
    public Dictionary<int, Assignment> Assignments { get; set; } = new();
}

public sealed class Profile
{
    public string Name { get; set; } = "BlueStacks workspace";
    public bool UseOmni { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseTaskManager
    {
        get; set;
    } // Legacy JSON; no longer an automatic tool.
    public bool UseGitBash { get; set; } = true;
    public List<PanelProfile> Panels
    {
        get; set;
    } = new()
    {
        new()
        {
            Name = "Players",
            Columns = 2,
            Rows = 3,
            Weight = 2
        },
        new()
        {
            Name = "Tools",
            Columns = 1,
            Rows = 3,
            Weight = 1
        }
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Panels is null || Panels.Count is < 1 or > 6)
            throw new InvalidDataException("A profile needs a name and 1–6 panels.");
        foreach (var p in Panels)
            if (p is null || p.Columns is < 1 or > 6 || p.Rows is < 1 or > 6 || !double.IsFinite(p.Weight) || p.Weight <= 0 || p.Assignments is null || p.Assignments.Any(a => a.Key < 0 || a.Key >= p.Columns * p.Rows || a.Value is null || string.IsNullOrEmpty(a.Value.ProcessName) || string.IsNullOrEmpty(a.Value.Title) || (a.Value.DefaultTool is { } tool && !Enum.IsDefined(tool))))
                throw new InvalidDataException("Invalid panel dimensions or window assignment.");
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
