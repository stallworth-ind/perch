using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WorkspaceHost;

public partial class MainWindow
{
    internal void RunProfileShortcutSmokeTest()
    {
        var previousProfile = profile;
        var previousPath = profilePath;
        string previousName = ProfileName.Text;
        string previousStatus = Status.Text;
        string folder = Path.Combine(Path.GetTempPath(), "perch-profile-save-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "fixture.json");
        try
        {
            profile = new Profile { Name = "Before saving" };
            profilePath = path;
            Profiles.Save(path, profile);
            string original = File.ReadAllText(path);
            profile.Name = "After saving";
            ProfileName.Text = profile.Name;
            foreach (bool approve in new[] { false, true })
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = OwnedWindows.Cast<Window>().Single(window => window.Title == "Save profile");
                    var buttons = ((StackPanel)dialog.Content).Children.OfType<Button>().ToArray();
                    if (approve) buttons.Single(button => (string)button.Content == "Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else dialog.Close(); // Closing, Escape, and Cancel all decline the save.
                }));
                ApplicationCommands.Save.Execute(null, this);
                if (!approve && (File.ReadAllText(path) != original || profilePath != path))
                    throw new Exception("Canceling profile save changed the file or current destination.");
                if (approve && (Profiles.Load(path).Name != "After saving" || Status.Text != $"Saved {path}"))
                    throw new Exception("Confirmed profile save failed through the Save command.");
            }
        }
        finally
        {
            profile = previousProfile;
            profilePath = previousPath;
            ProfileName.Text = previousName;
            Status.Text = previousStatus;
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }
}
