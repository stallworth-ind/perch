using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Perch.Authenticator;

// Independent of WPF and Perch profiles; this assembly can be hosted by a separate app.
public sealed class AuthenticatorVault : IDisposable
{
    const int Iterations = 600000;
    const int MaxFile = 2 * 1024 * 1024;
    static readonly byte[] Header = Encoding.ASCII.GetBytes("PERCHOTP1");
    readonly string path;
    readonly List<TotpAccount> accounts = new();
    byte[]? key, salt, diskHash;
    public bool IsUnlocked => key != null;
    public bool Exists => File.Exists(path);
    public IReadOnlyList<TotpAccount> Accounts => IsUnlocked ? accounts.AsReadOnly() : throw new InvalidOperationException("Unlock the authenticator first.");
    public DateTimeOffset LastActivity { get; private set; }
    public event Action? Changed;

    public AuthenticatorVault(string path) { this.path = path; }
    public void Touch() => LastActivity = DateTimeOffset.UtcNow;
    public void LockIfIdle(DateTimeOffset now, TimeSpan timeout)
    {
        if (IsUnlocked && now - LastActivity >= timeout) Lock();
    }
    public void Create(string password)
    {
        if (Exists || IsUnlocked) throw new InvalidOperationException("A vault already exists. Unlock it instead.");
        if (password.Length < 12) throw new InvalidDataException("Use a vault passphrase of at least 12 characters.");
        salt = RandomNumberGenerator.GetBytes(16); key = Derive(password, salt);
        try { Save(); Touch(); Changed?.Invoke(); }
        catch { Lock(); throw; }
    }
    public void Unlock(string password)
    {
        if (IsUnlocked) return;
        byte[] local = ReadBounded(path), envelope;
        byte[] loadedHash = SHA256.HashData(local);
        try { envelope = UnprotectLocal(local); }
        finally { CryptographicOperations.ZeroMemory(local); }
        byte[]? candidate = null;
        try
        {
            CheckEnvelope(envelope);
            var candidateSalt = envelope.AsSpan(Header.Length, 16).ToArray();
            candidate = Derive(password, candidateSalt);
            var restored = Decrypt(envelope, candidate);
            accounts.AddRange(restored); salt = candidateSalt; key = candidate; candidate = null; diskHash = loadedHash; Touch(); Changed?.Invoke();
        }
        finally { if (candidate != null) CryptographicOperations.ZeroMemory(candidate); CryptographicOperations.ZeroMemory(envelope); }
    }
    public void Lock()
    {
        foreach (var account in accounts) CryptographicOperations.ZeroMemory(account.Secret);
        accounts.Clear();
        if (key != null) CryptographicOperations.ZeroMemory(key);
        key = null; salt = null; diskHash = null; Changed?.Invoke();
    }
    public void Add(TotpAccount account)
    {
        RequireUnlocked(); account.Validate();
        if (accounts.Count >= 500) throw new InvalidDataException("Maximum 500 authenticator accounts.");
        if (accounts.Any(a => a.Id == account.Id)) throw new InvalidDataException("This account identifier is already in the vault.");
        if (accounts.Any(a => a.Issuer == account.Issuer && a.Name == account.Name && a.Secret.AsSpan().SequenceEqual(account.Secret)))
            throw new InvalidDataException("This account is already in the vault.");
        accounts.Add(account);
        try { Save(); }
        catch { accounts.Remove(account); throw; }
        Touch(); Changed?.Invoke();
    }
    public void Remove(string id)
    {
        RequireUnlocked(); var account = accounts.Single(a => a.Id == id); int index = accounts.IndexOf(account);
        accounts.RemoveAt(index);
        try { Save(); } catch { accounts.Insert(index, account); throw; }
        CryptographicOperations.ZeroMemory(account.Secret); Touch(); Changed?.Invoke();
    }
    public void Export(string destination)
    {
        RequireUnlocked();
        if (Path.GetFullPath(destination).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose a separate backup file.");
        var envelope = Encrypt();
        try { AtomicWrite(destination, envelope); } finally { CryptographicOperations.ZeroMemory(envelope); }
        Touch();
    }
    public int Import(string source, string password)
    {
        RequireUnlocked(); byte[] envelope = ReadBounded(source); byte[]? importKey = null;
        List<TotpAccount> incoming = new(), added = new();
        try
        {
            CheckEnvelope(envelope); importKey = Derive(password, envelope.AsSpan(Header.Length, 16));
            incoming = Decrypt(envelope, importKey);
            foreach (var account in incoming)
            {
                if (accounts.Any(a => a.Issuer == account.Issuer && a.Name == account.Name && a.Secret.AsSpan().SequenceEqual(account.Secret))) continue;
                account.Id = Guid.NewGuid().ToString("N"); added.Add(account); accounts.Add(account);
            }
            if (accounts.Count > 500) throw new InvalidDataException("Maximum 500 authenticator accounts.");
            Save(); Touch(); Changed?.Invoke(); return added.Count;
        }
        catch { foreach (var account in added) accounts.Remove(account); throw; }
        finally
        {
            foreach (var account in incoming.Where(a => !accounts.Contains(a))) CryptographicOperations.ZeroMemory(account.Secret);
            if (importKey != null) CryptographicOperations.ZeroMemory(importKey);
            CryptographicOperations.ZeroMemory(envelope);
        }
    }
    void RequireUnlocked() { if (!IsUnlocked) throw new InvalidOperationException("Unlock the authenticator first."); }
    void Save()
    {
        RequireUnlocked();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var gate = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (File.Exists(path))
        {
            byte[] current = ReadBounded(path);
            try
            {
                if (diskHash == null || !CryptographicOperations.FixedTimeEquals(diskHash, SHA256.HashData(current)))
                    throw new IOException("Vault changed in another window. Lock and unlock before editing.");
            }
            finally { CryptographicOperations.ZeroMemory(current); }
        }
        else if (diskHash != null) throw new IOException("Vault file was removed. Restore it before editing.");
        byte[] envelope = Encrypt(), local;
        try { local = ProtectLocal(envelope); } finally { CryptographicOperations.ZeroMemory(envelope); }
        try { AtomicWrite(path, local); diskHash = SHA256.HashData(local); } finally { CryptographicOperations.ZeroMemory(local); }
    }
    byte[] Encrypt()
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(accounts);
        try
        {
            byte[] result = new byte[Header.Length + 16 + 12 + 16 + plain.Length];
            Header.CopyTo(result, 0); salt!.CopyTo(result, Header.Length);
            var nonce = result.AsSpan(Header.Length + 16, 12); RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key!, 16);
            aes.Encrypt(nonce, plain, result.AsSpan(Header.Length + 44), result.AsSpan(Header.Length + 28, 16), result.AsSpan(0, Header.Length + 16));
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    static List<TotpAccount> Decrypt(byte[] envelope, byte[] derived)
    {
        byte[] plain = new byte[envelope.Length - Header.Length - 44];
        List<TotpAccount>? result = null;
        try
        {
            using var aes = new AesGcm(derived, 16);
            aes.Decrypt(envelope.AsSpan(Header.Length + 16, 12), envelope.AsSpan(Header.Length + 44), envelope.AsSpan(Header.Length + 28, 16), plain, envelope.AsSpan(0, Header.Length + 16));
            try { result = JsonSerializer.Deserialize<List<TotpAccount>>(plain) ?? throw new InvalidDataException("Invalid vault data."); }
            catch (JsonException) { throw new InvalidDataException("Invalid vault data."); }
            if (result.Count > 500 || result.Any(a => a is null)) throw new InvalidDataException("Invalid vault accounts.");
            foreach (var account in result) account.Validate();
            if (result.Select(a => a.Id).Distinct().Count() != result.Count) throw new InvalidDataException("Duplicate vault account identifiers.");
            return result;
        }
        catch
        {
            if (result != null) foreach (var account in result) if (account?.Secret != null) CryptographicOperations.ZeroMemory(account.Secret);
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    static byte[] Derive(string password, ReadOnlySpan<byte> salt) => Rfc2898DeriveBytes.Pbkdf2(password.AsSpan(), salt, Iterations, HashAlgorithmName.SHA256, 32);
    static void CheckEnvelope(byte[] data)
    {
        if (data.Length < Header.Length + 44 || data.Length > MaxFile || !data.AsSpan(0, Header.Length).SequenceEqual(Header))
            throw new InvalidDataException("Not a supported Perch Authenticator backup.");
    }
    static byte[] ReadBounded(string source)
    {
        using var stream = File.OpenRead(source);
        if (stream.Length > MaxFile) throw new InvalidDataException("Vault or backup is too large.");
        var bytes = new byte[stream.Length]; stream.ReadExactly(bytes); return bytes;
    }
    static void AtomicWrite(string target, byte[] data)
    {
        string full = Path.GetFullPath(target); Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { file.Write(data); file.Flush(true); } File.Move(temp, full, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
    static byte[] ProtectLocal(byte[] data) => OperatingSystem.IsWindows() ? ProtectWindows(data) : throw new PlatformNotSupportedException("Local vault storage requires Windows.");
    static byte[] UnprotectLocal(byte[] data) => OperatingSystem.IsWindows() ? UnprotectWindows(data) : throw new PlatformNotSupportedException("Local vault storage requires Windows.");
    public void Dispose() => Lock();
}
