using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace WorkspaceHost;

internal static class AuthenticatorTool
{
    internal const string Website = "https://openauthenticator.app/";
    internal const string AppId = "32411Skyost.OpenAuthenticator_yhymjcmmmq0ba!openauthenticator";

    internal static bool IsInstalled()
    {
        // Resolve the Store app registration, not a version-specific WindowsApps path.
        object? shell = null, folder = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder == null) return false;
            items = ((dynamic)folder).Items();
            for (int i = 0; i < (int)((dynamic)items).Count; i++)
            {
                object item = ((dynamic)items).Item(i);
                try { if (string.Equals((string)((dynamic)item).Path, AppId, StringComparison.OrdinalIgnoreCase)) return true; }
                finally { Marshal.FinalReleaseComObject(item); }
            }
            return false;
        }
        finally
        {
            foreach (var value in new[] { items, folder, shell })
                if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
        }
    }
    internal static void Launch()
    {
        if (!IsInstalled()) throw new FileNotFoundException("Open Authenticator by Skyost is not installed. Install it from Microsoft Store or " + Website + ", then retry. You can also start a portable copy and assign its window from Available Applications.");
        using var process = Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + AppId) { UseShellExecute = true });
    }
}
