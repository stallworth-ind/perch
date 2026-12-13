using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Perch.Authenticator;

namespace WorkspaceHost;

public sealed class AuthenticatorTile { } // Layout marker only. Vault data never enters profiles.

internal sealed class AuthenticatorTileView : UserControl, IDisposable
{
    static readonly Lazy<AuthenticatorVault> Shared = new(() => new AuthenticatorVault(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Stallworth", "Authenticator", "vault.dat")));
    static int sharedViews;
    readonly AuthenticatorVault vault;
    readonly bool shared;
    readonly StackPanel body = new();
    readonly TextBlock status = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly List<(TotpAccount Account, TextBlock Code, TextBlock Time, ProgressBar Progress)> rows = new();
    string? copied;
    DateTimeOffset clearClipboardAt;
    bool disposed;

    internal AuthenticatorTileView(AuthenticatorVault? testVault = null)
    {
        shared = testVault == null; vault = testVault ?? Shared.Value;
        if (shared) sharedViews++;
        Foreground = Brushes.WhiteSmoke;
        var root = new DockPanel { Margin = new Thickness(6) };
        var bar = new DockPanel();
        var menu = new Button { Content = "⋯", Width = 28, ToolTip = "Authenticator accounts, backup, and lock" };
        DockPanel.SetDock(menu, Dock.Right); bar.Children.Add(menu);
        bar.Children.Add(new TextBlock { Text = "AUTHENTICATOR · PROTOTYPE", FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); Content = root;
        var options = new ContextMenu();
        void Item(string text, Action action, bool unlocked = true)
        {
            var item = new MenuItem { Header = text }; options.Items.Add(item);
            item.Click += (_, _) => Run(action);
            options.Opened += (_, _) => item.IsEnabled = !unlocked || vault.IsUnlocked;
        }
        Item("Add setup key or account URI…", () => AddAccount());
        Item("Import QR image…", ImportQr);
        Item("Export encrypted backup…", Export);
        Item("Import encrypted backup…", Import);
        Item("Lock", vault.Lock);
        menu.Click += (_, _) => { options.PlacementTarget = menu; options.IsOpen = true; };
        vault.Changed += VaultChanged;
        SystemEvents.SessionSwitch += SessionSwitch;
        timer.Tick += (_, _) => Run(Refresh);
        timer.Start(); Render();
        PreviewMouseDown += (_, _) => { if (vault.IsUnlocked) vault.Touch(); };
        PreviewKeyDown += (_, _) => { if (vault.IsUnlocked) vault.Touch(); };
    }
    void SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or SessionSwitchReason.RemoteDisconnect)
            Dispatcher.BeginInvoke(new Action(() => { if (!disposed) vault.Lock(); }));
    }
    void VaultChanged()
    {
        if (disposed) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(VaultChanged)); return; }
        if (!vault.IsUnlocked) ClearCopied();
        Render();
    }
    void Run(Action action)
    {
        try { action(); }
        catch (CryptographicException) { status.Text = "Incorrect passphrase, damaged data, or vault unavailable to this Windows account."; }
        catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException or NotSupportedException or FormatException)
        { status.Text = e is InvalidDataException ? e.Message : "Could not complete the authenticator action. Check the input, file access, or clipboard and retry."; }
    }
    static Button Button(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(3), Padding = new Thickness(8, 3, 8, 3) };
        button.Click += (_, _) => action(); return button;
    }
    void Render()
    {
        body.Children.Clear(); rows.Clear(); status.Text = "";
        if (!vault.IsUnlocked)
        {
            bool create = !vault.Exists;
            body.Children.Add(new TextBlock { Text = create ? "Create your authenticator vault" : "Authenticator locked", FontSize = 15, Margin = new Thickness(3, 12, 3, 8), TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Text = create ? "Choose a passphrase (12+ characters). You will need it to unlock and restore backups." : "Enter your vault passphrase.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3) });
            var password = new PasswordBox { Margin = new Thickness(3), MaxLength = 1024, ToolTip = "Vault passphrase" }; body.Children.Add(password);
            var confirm = new PasswordBox { Margin = new Thickness(3), MaxLength = 1024, ToolTip = "Confirm passphrase" };
            if (create) { body.Children.Add(new TextBlock { Text = "Confirm passphrase", Margin = new Thickness(3) }); body.Children.Add(confirm); }
            void Unlock() => Run(() =>
            {
                try
                {
                    if (create)
                    {
                        if (password.Password != confirm.Password) throw new InvalidDataException("Passphrases do not match.");
                        vault.Create(password.Password);
                    }
                    else vault.Unlock(password.Password);
                }
                finally { password.Clear(); confirm.Clear(); }
            });
            body.Children.Add(Button(create ? "Create vault" : "Unlock", Unlock));
            password.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && !create) Unlock(); };
            if (create) body.Children.Add(new TextBlock { Text = "Restoring a backup? Create a local vault, then choose Import encrypted backup from the menu.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 10, 3, 3), Opacity = 0.7 });
            return;
        }
        if (vault.Accounts.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "No accounts yet. Add a setup key or import a QR image from the menu.", Margin = new Thickness(3, 12, 3, 6), TextWrapping = TextWrapping.Wrap });
            body.Children.Add(Button("Add account", () => Run(() => AddAccount())));
        }
        foreach (var account in vault.Accounts)
        {
            var panel = new StackPanel { Margin = new Thickness(7, 5, 7, 5) };
            var border = new Border { Child = panel, Margin = new Thickness(0, 4, 0, 0), CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(26, 39, 55)) };
            panel.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(account.Issuer) ? account.Name : account.Issuer + " · " + account.Name,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 });
            var line = new DockPanel();
            var copy = Button("Copy", () => Run(() => Copy(account.Id))); DockPanel.SetDock(copy, Dock.Right); line.Children.Add(copy);
            var code = new TextBlock { FontSize = 26, FontFamily = new FontFamily("Consolas"), Foreground = new SolidColorBrush(Color.FromRgb(99, 197, 218)), VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(code); panel.Children.Add(line);
            var time = new TextBlock { FontSize = 10, Opacity = 0.7 }; panel.Children.Add(time);
            var progress = new ProgressBar { Height = 3, Minimum = 0, Maximum = account.Period, Margin = new Thickness(0, 3, 0, 0) }; panel.Children.Add(progress);
            var context = new ContextMenu(); var remove = new MenuItem { Header = "Delete account…" }; context.Items.Add(remove);
            remove.Click += (_, _) => Run(() =>
            {
                if (!vault.IsUnlocked) return;
                if (MessageBox.Show(Window.GetWindow(this), "Delete this account from the Perch vault? This does not disable 2FA on the service. Keep a working backup or another authenticator.", "Delete account", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    vault.Remove(account.Id);
            }); border.ContextMenu = context;
            body.Children.Add(border); rows.Add((account, code, time, progress));
        }
        Refresh();
    }
    void Refresh()
    {
        if (copied != null && DateTimeOffset.UtcNow >= clearClipboardAt) ClearCopied();
        if (!vault.IsUnlocked) return;
        vault.LockIfIdle(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        if (!vault.IsUnlocked) return;
        long seconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var row in rows)
        {
            string code = Totp.Code(row.Account, seconds);
            row.Code.Text = code.Insert(code.Length / 2, " ");
            int remaining = row.Account.Period - (int)(seconds % row.Account.Period);
            row.Time.Text = $"{remaining}s"; row.Progress.Value = remaining;
        }
    }
    void Copy(string id)
    {
        if (!vault.IsUnlocked) return;
        copied = Totp.Code(vault.Accounts.Single(a => a.Id == id), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Clipboard.SetText(copied); clearClipboardAt = DateTimeOffset.UtcNow.AddSeconds(15); vault.Touch();
        status.Text = "Copied. Clipboard clears after 15 seconds if unchanged.";
    }
    void ClearCopied()
    {
        try { if (copied != null && Clipboard.ContainsText() && Clipboard.GetText() == copied) Clipboard.Clear(); }
        catch (System.Runtime.InteropServices.COMException) { }
        copied = null;
    }
    Window Dialog(string title, StackPanel panel)
    {
        panel.Margin = new Thickness(16);
        var window = new Window { Title = title, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Width = 440, Height = 490,
            Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)), Foreground = Brushes.WhiteSmoke };
        void CloseOnLock() { if (!vault.IsUnlocked && window.IsVisible) window.Close(); }
        vault.Changed += CloseOnLock;
        window.Closed += (_, _) => vault.Changed -= CloseOnLock;
        return window;
    }
    void AddAccount(TotpAccount? imported = null)
    {
        if (!vault.IsUnlocked) return;
        var panel = new StackPanel();
        void Label(string text) => panel.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 8, 0, 3), TextWrapping = TextWrapping.Wrap });
        Label(imported == null ? "Paste a Base32 setup key or a single otpauth://totp URI." : "Confirm the account from the QR image.");
        Label("Service / issuer"); var issuer = new TextBox { Text = imported?.Issuer ?? "", MaxLength = 200 }; panel.Children.Add(issuer);
        Label("Account name"); var name = new TextBox { Text = imported?.Name ?? "", MaxLength = 200 }; panel.Children.Add(name);
        var secret = new PasswordBox { MaxLength = 8192 };
        if (imported == null) { Label("Secret setup key or account URI"); panel.Children.Add(secret); }
        Label("Algorithm"); var algorithm = new ComboBox { ItemsSource = new[] { "SHA1", "SHA256", "SHA512" }, SelectedItem = imported?.Algorithm ?? "SHA1" }; panel.Children.Add(algorithm);
        Label("Digits"); var digits = new ComboBox { ItemsSource = new[] { 6, 8 }, SelectedItem = imported?.Digits ?? 6 }; panel.Children.Add(digits);
        Label("Period (seconds)"); var period = new TextBox { Text = (imported?.Period ?? 30).ToString() }; panel.Children.Add(period);
        var error = new TextBlock { Foreground = Brushes.Salmon, TextWrapping = TextWrapping.Wrap }; panel.Children.Add(error);
        var dialog = Dialog("Add authenticator account", panel);
        bool retained = false;
        panel.Children.Add(Button("Add account", () =>
        {
            TotpAccount? account = null;
            try
            {
                if (!vault.IsUnlocked) return;
                string value = secret.Password.Trim();
                if (imported != null)
                {
                    if (!int.TryParse(period.Text, out int seconds)) throw new InvalidDataException("Enter a numeric period.");
                    account = imported; account.Algorithm = (string)algorithm.SelectedItem; account.Digits = (int)digits.SelectedItem; account.Period = seconds;
                }
                else if (value.StartsWith("otpauth:", StringComparison.OrdinalIgnoreCase)) account = Totp.ParseUri(value);
                else
                {
                    if (!int.TryParse(period.Text, out int seconds)) throw new InvalidDataException("Enter a numeric period.");
                    account = new TotpAccount { Secret = Totp.DecodeBase32(value), Algorithm = (string)algorithm.SelectedItem, Digits = (int)digits.SelectedItem, Period = seconds };
                }
                if (!string.IsNullOrWhiteSpace(issuer.Text)) account.Issuer = issuer.Text.Trim();
                if (!string.IsNullOrWhiteSpace(name.Text)) account.Name = name.Text.Trim();
                account.Validate(); vault.Add(account); retained = true; secret.Clear(); dialog.Close();
            }
            catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or InvalidOperationException or CryptographicException)
            {
                if (account != null && account != imported) CryptographicOperations.ZeroMemory(account.Secret);
                error.Text = e is InvalidDataException ? e.Message : "Could not save the account. Check your input and vault file access.";
            }
        }));
        try { dialog.ShowDialog(); }
        finally { secret.Clear(); if (!retained && imported != null) CryptographicOperations.ZeroMemory(imported.Secret); }
    }
    void ImportQr()
    {
        var picker = new OpenFileDialog { Title = "Import account QR image", Filter = "QR images|*.png;*.jpg;*.jpeg;*.bmp" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true || !vault.IsUnlocked) return;
        if (new FileInfo(picker.FileName).Length > 10 * 1024 * 1024) throw new InvalidDataException("QR image is too large.");
        using var stream = File.OpenRead(picker.FileName);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > 16000000) throw new InvalidDataException("QR image dimensions are too large.");
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[checked(converted.PixelWidth * converted.PixelHeight * 4)];
        try
        {
            converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
            var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = true };
            reader.Options.TryHarder = true; reader.Options.PossibleFormats = new[] { ZXing.BarcodeFormat.QR_CODE };
            var result = reader.Decode(new ZXing.RGBLuminanceSource(pixels, converted.PixelWidth, converted.PixelHeight, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32));
            if (result == null) throw new InvalidDataException("No readable account QR code found.");
            AddAccount(Totp.ParseUri(result.Text));
        }
        finally { CryptographicOperations.ZeroMemory(pixels); }
    }
    void Export()
    {
        var picker = new SaveFileDialog { Title = "Export encrypted authenticator backup", Filter = "Encrypted Perch Authenticator backup|*.perchotp", FileName = "authenticator-backup.perchotp" };
        if (picker.ShowDialog(Window.GetWindow(this)) == true && vault.IsUnlocked)
        { vault.Export(picker.FileName); status.Text = "Encrypted backup saved. Keep your vault passphrase separately; it cannot be recovered by Perch."; }
    }
    void Import()
    {
        var picker = new OpenFileDialog { Title = "Import encrypted authenticator backup", Filter = "Encrypted Perch Authenticator backup|*.perchotp" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true || !vault.IsUnlocked) return;
        var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = "Backup passphrase (accounts will be merged)", TextWrapping = TextWrapping.Wrap });
        var password = new PasswordBox { Margin = new Thickness(0, 8, 0, 8), MaxLength = 1024 }; panel.Children.Add(password);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Salmon }; panel.Children.Add(error);
        var dialog = Dialog("Restore authenticator backup", panel);
        panel.Children.Add(Button("Import", () =>
        {
            try
            {
                if (!vault.IsUnlocked) return;
                int count = vault.Import(picker.FileName, password.Password); password.Clear(); dialog.Close(); status.Text = $"Imported {count} account(s). Existing accounts kept.";
            }
            catch (Exception e) when (e is InvalidDataException or IOException or CryptographicException or ArgumentException)
            { password.Clear(); error.Text = "Could not import the backup. Check its passphrase, format, and file access."; }
        }));
        try { dialog.ShowDialog(); } finally { password.Clear(); }
    }
    internal bool IsLocked => !vault.IsUnlocked && rows.Count == 0;
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        timer.Stop(); SystemEvents.SessionSwitch -= SessionSwitch; vault.Changed -= VaultChanged;
        ClearCopied(); body.Children.Clear(); rows.Clear();
        if (shared && --sharedViews == 0) vault.Lock();
    }
}
