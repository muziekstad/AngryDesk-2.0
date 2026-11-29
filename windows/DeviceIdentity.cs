using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace AngryDesk;

internal static class DeviceIdentity
{
    public static string DisplayNumber(Guid id)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(id.ToByteArray(), digest);
        ulong value = BinaryPrimitives.ReadUInt64BigEndian(digest) % 1_000_000_000_000UL;
        return value.ToString("D12", CultureInfo.InvariantCulture);
    }

    public static string LoadOrCreate(string directory) => Load(directory, null);
    internal static string LoadForMachine(string commonDirectory, string profileDirectory) =>
        Load(commonDirectory, Path.Combine(profileDirectory, "device-id"));

    private static string Load(string directory, string? legacyPath)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "device-id");
        if (!File.Exists(path))
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string candidate = legacyPath is not null && File.Exists(legacyPath) ? ReadId(legacyPath) : Guid.NewGuid().ToString("D");
                File.WriteAllText(temporary, candidate);
                try
                {
                    File.Move(temporary, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Another process created the identity first.
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        return ReadId(path);
    }

    private static string ReadId(string path)
    {
        string stored;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                // A different process may still hold its rename handle after publishing the complete file.
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new StreamReader(file);
                stored = reader.ReadToEnd().Trim();
                break;
            }
            catch (IOException ex) when (attempt < 8 && (ex.HResult & 0xffff) is 32 or 33)
            {
                Thread.Sleep(25);
            }
        }
        if (!Guid.TryParseExact(stored, "D", out Guid id) || id == Guid.Empty)
            throw new IOException("Ongeldige opgeslagen apparaat-ID.");

        return id.ToString("D");
    }
}
