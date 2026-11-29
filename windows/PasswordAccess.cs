using System.Security.Cryptography;
using System.Text;

namespace AngryDesk;

internal sealed class PasswordKey
{
    private readonly byte[] key;
    internal string Number { get; }
    internal Guid? ExpectedId { get; }
    internal static bool IsNumber(string value) => value.Length == 12 && value.All(char.IsAsciiDigit);

    private PasswordKey(string number, byte[] key, Guid? expectedId = null)
    {
        if (!IsNumber(number) || key.Length != 32) throw new ArgumentException("Ongeldig pc-nummer of sleutel.");
        Number = number;
        this.key = key;
        ExpectedId = expectedId;
    }

    internal static PasswordKey Derive(string number, string password, Guid? expectedId = null)
    {
        if (!IsNumber(number) || string.IsNullOrWhiteSpace(password) || password.Length > 256)
            throw new ArgumentException("Vul een pc-nummer van 12 cijfers en het bijbehorende wachtwoord in.");
        byte[] salt = Encoding.UTF8.GetBytes("AngryDesk password access v1/" + number);
        return new PasswordKey(number, Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000,
            HashAlgorithmName.SHA256, 32), expectedId);
    }

    internal byte[] Locator() => Encoding.ASCII.GetBytes("AngryDesk device v1/" + Number);
    internal char[] PakeSecret() => Convert.ToHexString(key).ToCharArray();
    internal byte[] SessionProof() => HMACSHA256.HashData(key, "AngryDesk device TLS proof v1"u8);
    internal void VerifyPeer(Guid id)
    {
        if (id == Guid.Empty || DeviceIdentity.DisplayNumber(id) != Number || (ExpectedId.HasValue && ExpectedId != id))
            throw new IOException("De verbonden computer komt niet overeen met het gekozen apparaat.");
    }

    internal byte[] Protect(SessionAccess access)
    {
        if (access is not (SessionAccess.View or SessionAccess.Control)) throw new ArgumentException("Kies een toegangsrecht.");
        byte[] clear = [1, (byte)access, .. key];
        try { return ProtectedData.Protect(clear, Locator(), DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal static PasswordProfile Unprotect(string number, byte[] data)
    {
        byte[] clear = ProtectedData.Unprotect(data, Encoding.ASCII.GetBytes("AngryDesk device v1/" + number),
            DataProtectionScope.CurrentUser);
        try
        {
            if (clear.Length != 34 || clear[0] != 1 || (SessionAccess)clear[1] is not (SessionAccess.View or SessionAccess.Control))
                throw new CryptographicException("De opgeslagen wachtwoordinstelling is ongeldig.");
            return new PasswordProfile(new PasswordKey(number, clear[2..]), (SessionAccess)clear[1]);
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
}

internal sealed record PasswordProfile(PasswordKey Key, SessionAccess Access);

internal sealed class PasswordStore(string directory, string number)
{
    private string PathName => Path.Combine(directory, "password-access.dat");

    internal PasswordProfile? Load() =>
        File.Exists(PathName) ? PasswordKey.Unprotect(number, File.ReadAllBytes(PathName)) : null;

    internal void Save(PasswordProfile profile)
    {
        if (profile.Key.Number != number) throw new ArgumentException("Pc-nummer komt niet overeen.");
        Directory.CreateDirectory(directory);
        string temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, profile.Key.Protect(profile.Access));
            File.Move(temp, PathName, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal void Remove() => File.Delete(PathName);
}
