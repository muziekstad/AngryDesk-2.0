namespace AngryDesk;

internal static class SelfTest
{
    public static int Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "AngryDesk-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string identity = DeviceIdentity.LoadOrCreate(directory);
            if (!Guid.TryParseExact(identity, "D", out Guid id) || id == Guid.Empty ||
                DeviceIdentity.LoadOrCreate(directory) != identity ||
                AddressBook.NormalizeId(identity.ToUpperInvariant()) != identity)
                return 5;

            string deviceNumber = DeviceIdentity.DisplayNumber(id);
            if (deviceNumber.Length != 12 || deviceNumber.Any(character => !char.IsAsciiDigit(character)) ||
                deviceNumber != DeviceIdentity.DisplayNumber(Guid.Parse(identity)) ||
                new Computer(identity, "").DisplayId != deviceNumber)
                return 10;

            string path = Path.Combine(directory, "address-book.json");
            var book = new AddressBook(path);
            for (int index = 1; index <= AddressBook.Capacity; index++)
                book.Save(index.ToString(System.Globalization.CultureInfo.InvariantCulture), "");

            try
            {
                book.Save("501", "");
                return 1;
            }
            catch (InvalidOperationException) { }

            book.Save(" 1 ", " Werk ");
            var reopened = new AddressBook(path);
            if (reopened.Read().Count != AddressBook.Capacity || reopened.Read()[0] != new Computer("1", "Werk"))
                return 2;

            reopened.ToggleFavorite("1");
            reopened.Save("1", "Werk bijgewerkt");
            if (!book.Read()[0].Favorite)
                return 8;

            reopened.Delete("1");
            reopened.Save("501", "Laptop");
            if (book.Read().Count != AddressBook.Capacity || book.Read()[^1] != new Computer("501", "Laptop"))
                return 3;

            var history = new AddressBook(Path.Combine(directory, "history.json"));
            var connected = DateTimeOffset.UtcNow;
            history.RecordConnection(id, connected);
            history.Save(identity, "Werkcomputer");
            history.ToggleFavorite(identity);
            history.RecordConnection(id, connected.AddMinutes(1));
            var saved = history.Read();
            if (saved.Count != 1 || saved[0] != new Computer(identity, "Werkcomputer", true, connected.AddMinutes(1)))
                return 9;

            try
            {
                AddressBook.NormalizeId("--password");
                return 4;
            }
            catch (ArgumentException)
            {
                return !SessionTransportTest.RunAsync().GetAwaiter().GetResult() ? 6
                    : InvitationTest.RunAsync().GetAwaiter().GetResult() ? 0 : 11;
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
