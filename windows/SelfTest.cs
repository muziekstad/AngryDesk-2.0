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
                if (!SessionTransportTest.RunAsync().GetAwaiter().GetResult()) return 6;
                if (!InvitationTest.RunAsync().GetAwaiter().GetResult()) return 11;
                return CheckSharingBar();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static int CheckSharingBar()
    {
        // Create the real form without triggering Shown, which would register an invitation.
        using var window = new ScreenSessionWindow(null, _ => { });
        var workArea = Screen.FromHandle(window.Handle).WorkingArea;
        var setupBounds = window.Bounds;
        window.ShowSharingBar(workArea);
        if (!workArea.Contains(window.Bounds) || window.Height >= setupBounds.Height ||
            !window.TopMost || window.MaximizeBox ||
            !window.Controls.OfType<Button>().Any(b => b.Text == "Delen stoppen" && b.Dock == DockStyle.Fill))
            return 12;

        window.RestoreSessionWindow();
        return window.Bounds == setupBounds && !window.TopMost && window.MaximizeBox ? 0 : 13;
    }
}
