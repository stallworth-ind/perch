using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Roost.Authenticator;

namespace WorkspaceHost;

internal static class NativeAuthenticatorSelfTest
{
    internal static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "perch-auth-ui-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        try
        {
            using var vault = new AuthenticatorVault(Path.Combine(folder, "vault.dat"));
            vault.Create("synthetic test passphrase");
            vault.Add(Totp.ParseUri("otpauth://totp/Example:fixture%40example.test?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Example"));
            using (var roost = new RoostDashboardView(testVault: vault))
            {
                if (roost.Authenticator != null) throw new Exception("Roost opened the vault before selecting Authenticator.");
                roost.SelectAuthenticator();
                var authenticator = roost.Authenticator;
                if (authenticator == null || authenticator.IsLocked) throw new Exception("Roost Authenticator tab did not open the fixture vault.");
                roost.SelectProcesses(); roost.SelectTerminal(); roost.Pause(); roost.SelectAuthenticator();
                if (roost.Authenticator != authenticator || authenticator.IsLocked)
                    throw new Exception("Roost tab switching or diagnostics pause replaced or locked the authenticator.");
                vault.Lock();
                if (!authenticator.IsLocked) throw new Exception("Roost Authenticator failed to reflect vault locking.");
                vault.Unlock("synthetic test passphrase");
            }
            var oldOptOut = JsonSerializer.Deserialize<Profile>("{\"UseOmni\":false}")!;
            if (oldOptOut.UseRoost || !JsonSerializer.Serialize(oldOptOut).Contains("\"UseOmni\":false"))
                throw new Exception("Roost lost the legacy diagnostics opt-out setting.");
            var profile = Profile.Classic(); profile.Panels[0].Authenticators[0] = new AuthenticatorTile();
            string json = JsonSerializer.Serialize(profile);
            var restored = JsonSerializer.Deserialize<Profile>(json)!; restored.Validate();
            if (restored.Panels[0].Authenticators.Count != 1 || json.Contains("Secret") || json.Contains("fixture@example.test") || json.Contains("GEZDG"))
                throw new Exception("Authenticator profile marker leaked account data.");
            profile.Panels[0].Timers[0] = new TeamTimer();
            bool rejected = false; try { profile.Validate(); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Overlapping authenticator tile accepted.");
            var legacy = JsonSerializer.Deserialize<Profile>("{\"Name\":\"Legacy\",\"Panels\":[{\"Name\":\"Tools\"}]}")!; legacy.Validate();
            if (legacy.Panels[0].Authenticators.Count != 0) throw new Exception("Legacy profile gained an authenticator.");

            // QR fixture contains only the published RFC test secret.
            var writer = new ZXing.BarcodeWriterPixelData { Format = ZXing.BarcodeFormat.QR_CODE,
                Options = new ZXing.Common.EncodingOptions { Width = 300, Height = 300, Margin = 4 } };
            var pixels = writer.Write("otpauth://totp/Example:QRfixture?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Example");
            var reader = new ZXing.BarcodeReaderGeneric();
            var qr = reader.Decode(new ZXing.RGBLuminanceSource(pixels.Pixels, pixels.Width, pixels.Height, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32));
            if (qr == null || Totp.ParseUri(qr.Text).Name != "QRfixture") throw new Exception("QR account decode failed.");
            foreach (var size in new[] { (240, 220), (298, 280), (520, 440) })
            {
                using var view = new AuthenticatorTileView(vault);
                var window = new Window { Content = view, Width = size.Item1, Height = size.Item2, WindowStyle = WindowStyle.None,
                    Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)), ShowInTaskbar = false, Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
                try
                {
                    window.Show(); window.UpdateLayout();
                    if (view.DesiredSize.Width > size.Item1 + 1) throw new Exception("Native authenticator overflows compact tile width.");
                    var bitmap = new RenderTargetBitmap(size.Item1, size.Item2, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(Path.GetTempPath(), $"perch-native-auth-{size.Item1}.png")); png.Save(file);
                }
                finally { window.Close(); }
            }
            var host = new MainWindow(false) { ShowInTaskbar = false, Opacity = 0 };
            try { host.Show(); host.UpdateLayout(); host.RunNativeAuthenticatorSmokeTest(vault); }
            finally { host.Close(); }
        }
        finally { foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }
}
