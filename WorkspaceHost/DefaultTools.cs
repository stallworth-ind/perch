using System.Diagnostics;
using System.IO;

namespace WorkspaceHost;

public enum DefaultToolKind
{
    TaskManager = 0, // Retained for reading older profiles.
    GitBash = 1,
    Omni = 2,
    Authenticator = 3
}

internal static class DefaultTools
{
    public static readonly DefaultToolKind[] AutomaticKinds = { DefaultToolKind.Omni, DefaultToolKind.GitBash };

    public static int Slot(DefaultToolKind tool) => tool == DefaultToolKind.GitBash ? 2 : 1;

    public static string Name(DefaultToolKind tool) => tool switch
    {
        DefaultToolKind.Omni => "Omni",
        DefaultToolKind.TaskManager => "Task Manager",
        DefaultToolKind.Authenticator => "Open Authenticator",
        _ => "Git Bash"
    };

    public static bool Enabled(Profile profile, DefaultToolKind tool) =>
        tool == DefaultToolKind.Omni ? profile.UseOmni : tool == DefaultToolKind.GitBash && profile.UseGitBash;

    public static bool Matches(DefaultToolKind tool, WindowInfo window)
    {
        if (tool == DefaultToolKind.Authenticator)
            return window.ProcessName.Equals("open_authenticator", StringComparison.OrdinalIgnoreCase);
        if (tool == DefaultToolKind.Omni)
            return window.ProcessName.Equals("omni-monitor", StringComparison.OrdinalIgnoreCase);
        if (tool == DefaultToolKind.TaskManager)
            return window.ProcessName.Equals("Taskmgr", StringComparison.OrdinalIgnoreCase);

        // Git Bash often uses a directory or '/usr/bin/bash --login' as its title.
        if (window.ProcessName.Equals("mintty", StringComparison.OrdinalIgnoreCase))
        {
            if (window.Title.Contains("Git Bash", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(window.ExecutablePath))
            {
                var directory = Path.GetDirectoryName(window.ExecutablePath);
                return directory != null && File.Exists(Path.GetFullPath(Path.Combine(directory, "..", "..", "git-bash.exe")));
            }
            return false;
        }

        return window.ProcessName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) &&
            window.Title.Contains("Git Bash", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? FindGitBash(IEnumerable<string> roots)
    {
        return roots.Where(root => !string.IsNullOrWhiteSpace(root))
            .Select(root => Path.Combine(root, "Git", "git-bash.exe"))
            .FirstOrDefault(File.Exists);
    }

    public static void Launch(DefaultToolKind tool)
    {
        if (tool == DefaultToolKind.Authenticator) { AuthenticatorTool.Launch(); return; }
        if (tool == DefaultToolKind.Omni)
            throw new InvalidOperationException("Omni is started by the host's docked monitor controller.");
        string? executable;
        if (tool == DefaultToolKind.TaskManager)
        {
            executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Taskmgr.exe");
        }
        else
        {
            executable = FindGitBash(new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            });

            if (executable == null)
            {
                var path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = Path.GetFullPath(Path.Combine(directory.Trim('"'), "..", "git-bash.exe"));
                    if (File.Exists(candidate))
                    {
                        executable = candidate;
                        break;
                    }
                }
            }
        }

        if (executable == null || !File.Exists(executable))
            throw new FileNotFoundException($"{Name(tool)} was not found. Install it or start it manually, then assign its window from Available Applications.");

        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            WorkingDirectory = Environment.CurrentDirectory
        });
    }
}
