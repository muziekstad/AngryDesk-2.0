namespace AngryDesk;

internal static class DeviceIdentity
{
    public static string LoadOrCreate(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "device-id");
        if (!File.Exists(path))
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, Guid.NewGuid().ToString("D"));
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

        string stored = File.ReadAllText(path).Trim();
        if (!Guid.TryParseExact(stored, "D", out Guid id) || id == Guid.Empty)
            throw new IOException("Ongeldige opgeslagen apparaat-ID.");

        return id.ToString("D");
    }
}
