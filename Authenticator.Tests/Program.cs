using System.Security.Cryptography;
using System.Text;
using Perch.Authenticator;

static void Require(bool condition, string description) { if (!condition) throw new Exception(description); }
static void Reject(Action action, string description)
{
    try { action(); } catch (Exception e) when (e is InvalidDataException or IOException or CryptographicException or InvalidOperationException or ArgumentException) { return; }
    throw new Exception(description);
}

// RFC 6238 Appendix B: SHA1/SHA256/SHA512, including 64-bit timestamps.
long[] times = { 59, 1111111109, 1111111111, 1234567890, 2000000000, 20000000000 };
string[][] expected = {
    new[] { "94287082", "07081804", "14050471", "89005924", "69279037", "65353130" },
    new[] { "46119246", "68084774", "67062674", "91819424", "90698825", "77737706" },
    new[] { "90693936", "25091201", "99943326", "93441116", "38618901", "47863826" }
};
string[] seeds = { "12345678901234567890", "12345678901234567890123456789012", "1234567890123456789012345678901234567890123456789012345678901234" };
for (int i = 0; i < 3; i++)
{
    var account = new TotpAccount { Name = "RFC fixture", Secret = Encoding.ASCII.GetBytes(seeds[i]), Digits = 8, Algorithm = new[] { "SHA1", "SHA256", "SHA512" }[i] };
    for (int j = 0; j < times.Length; j++) Require(Totp.Code(account, times[j]) == expected[i][j], $"RFC vector {i}/{j} failed.");
    account.Digits = 6; Require(Totp.Code(account, 59) == expected[i][0][2..], "Six-digit truncation failed.");
    Require(Totp.Code(account, 59) == Totp.Code(account, 30) && Totp.Code(account, 59) != Totp.Code(account, 60), "Period boundary failed.");
    CryptographicOperations.ZeroMemory(account.Secret);
}
const string setup = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
var parsed = Totp.ParseUri("otpauth://totp/Example%3Aalice%40example.test?secret=" + setup + "&issuer=Example&algorithm=SHA256&digits=8&period=60");
Require(parsed.Name == "alice@example.test" && parsed.Issuer == "Example" && parsed.Algorithm == "SHA256" && parsed.Digits == 8 && parsed.Period == 60, "Account URI parameters lost.");
Require(Totp.DecodeBase32(setup.ToLowerInvariant()).SequenceEqual(Encoding.ASCII.GetBytes(seeds[0])), "Base32 decoding failed.");
Reject(() => Totp.DecodeBase32("NOT!BASE32"), "Invalid Base32 accepted.");
Reject(() => Totp.ParseUri("otpauth://hotp/Test?secret=" + setup), "HOTP accepted as TOTP.");
Reject(() => Totp.ParseUri("otpauth://totp/Test?secret=" + setup + "&secret=" + setup), "Duplicate URI parameter accepted.");
Reject(() => Totp.ParseUri("otpauth://totp/Test?secret=" + setup + "&period=0"), "Invalid period accepted.");
Reject(() => Totp.ParseUri("otpauth://totp/Test?secret=" + setup + "&algorithm=MD5"), "Invalid algorithm accepted.");

string folder = Path.Combine(Path.GetTempPath(), "perch-auth-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
try
{
    string path = Path.Combine(folder, "vault.dat"), backup = Path.Combine(folder, "backup.perchotp");
    using var vault = new AuthenticatorVault(path);
    Reject(() => vault.Create("short"), "Weak setup password accepted.");
    vault.Create("test vault passphrase one"); vault.Add(parsed);
    byte[] originalSecret = parsed.Secret.ToArray();
    string code = Totp.Code(parsed, 1234567890);
    vault.Export(backup);
    Require(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(parsed.Name) && !Encoding.UTF8.GetString(File.ReadAllBytes(backup)).Contains(parsed.Name), "Account name leaked into stored files.");
    vault.Lock(); Require(!vault.IsUnlocked && parsed.Secret.All(b => b == 0), "Lock retained account secrets.");
    Reject(() => _ = vault.Accounts, "Locked vault exposed accounts.");
    Reject(() => vault.Unlock("incorrect passphrase"), "Wrong passphrase unlocked vault.");
    Require(!vault.IsUnlocked, "Failed unlock retained session.");
    vault.Unlock("test vault passphrase one"); Require(Totp.Code(vault.Accounts.Single(), 1234567890) == code, "Reopened vault changed code.");
    using var stale = new AuthenticatorVault(path); stale.Unlock("test vault passphrase one");
    vault.Add(new TotpAccount { Name = "Second fixture", Secret = originalSecret.ToArray() });
    Reject(() => stale.Remove(stale.Accounts[0].Id), "Stale process overwrote newer vault data.");
    using var destination = new AuthenticatorVault(Path.Combine(folder, "restored.dat")); destination.Create("different vault passphrase");
    Reject(() => destination.Import(backup, "wrong passphrase"), "Wrong backup passphrase accepted.");
    Require(destination.Accounts.Count == 0, "Failed import modified destination.");
    Require(destination.Import(backup, "test vault passphrase one") == 1 && Totp.Code(destination.Accounts[0], 1234567890) == code, "Portable encrypted backup restore failed.");
    Require(destination.Import(backup, "test vault passphrase one") == 0, "Duplicate import added another account.");
    byte[] damaged = File.ReadAllBytes(backup); damaged[^1] ^= 1; File.WriteAllBytes(backup, damaged);
    Reject(() => destination.Import(backup, "test vault passphrase one"), "Tampered backup accepted.");
    Require(destination.Accounts.Count == 1, "Tampered import altered accounts.");
    string id = destination.Accounts[0].Id; byte[] deletedSecret = destination.Accounts[0].Secret;
    destination.Remove(id); Require(destination.Accounts.Count == 0 && deletedSecret.All(b => b == 0), "Deletion retained secret.");
    destination.Lock(); destination.Unlock("different vault passphrase"); Require(destination.Accounts.Count == 0, "Deletion was not persisted.");
    destination.LockIfIdle(destination.LastActivity.AddMinutes(4), TimeSpan.FromMinutes(5)); Require(destination.IsUnlocked, "Vault locked before timeout.");
    destination.LockIfIdle(destination.LastActivity.AddMinutes(5), TimeSpan.FromMinutes(5)); Require(!destination.IsUnlocked, "Vault failed to auto-lock.");
    Reject(() => vault.Export(path), "Backup overwrote live vault.");
    CryptographicOperations.ZeroMemory(originalSecret);
    Console.WriteLine("PASS: 18 RFC 6238 vectors, six-digit codes, period boundaries, Base32/URI validation, passphrase+DPAPI vault, secret clearing, wrong passwords, portable backup, deduplication, tamper rejection, deletion, and concurrent-write protection. Temporary fixtures only.");
}
finally
{
    // Only remove this test's explicitly created temporary directory.
    foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
    Directory.Delete(folder);
}
