using System.Text.Json;
using System.Text.RegularExpressions;

namespace AngryDesk;

internal record Computer(string Id, string Name, bool Favorite = false, DateTimeOffset? LastConnected = null)
{
    public string DisplayId => Guid.TryParseExact(Id, "D", out Guid device) ? DeviceIdentity.DisplayNumber(device) : Id;

    public override string ToString() => (Favorite ? "★  " : "") + (Name.Length == 0 ? DisplayId : $"{Name}  ·  {DisplayId}");
}

internal sealed class AddressBook(string path)
{
    public const int Capacity = 500;
    internal string DirectoryName => Path.GetDirectoryName(path)!;

    public List<Computer> Read() => File.Exists(path)
        ? JsonSerializer.Deserialize<List<Computer>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Het adresboek bevat geen geldige gegevens.")
        : [];

    public static string NormalizeId(string value)
    {
        string id = value.Trim().Replace(" ", "");
        if (Guid.TryParseExact(value.Trim(), "D", out Guid deviceId) && deviceId != Guid.Empty)
            return deviceId.ToString("D");
        return Regex.IsMatch(id, @"\A[0-9]{1,40}\z")
            ? id
            : throw new ArgumentException("Vul een geldige AngryDesk-ID in.");
    }

    public void Save(string value, string name)
    {
        string id = NormalizeId(value);
        List<Computer> entries = Read();
        int index = entries.FindIndex(computer => computer.Id == id);
        Computer computer = index >= 0 ? entries[index] with { Name = name.Trim() } : new(id, name.Trim());
        if (index >= 0)
            entries[index] = computer;
        else if (entries.Count < Capacity)
            entries.Add(computer);
        else
            throw new InvalidOperationException("Het adresboek bevat al 500 computers.");

        Write(entries);
    }

    public void RecordConnection(Guid deviceId, DateTimeOffset connectedAt)
    {
        string id = NormalizeId(deviceId.ToString("D"));
        List<Computer> entries = Read();
        string number = DeviceIdentity.DisplayNumber(deviceId);
        var numeric = entries.Find(c => c.Id == number);
        if (numeric is not null) entries.Remove(numeric);
        int index = entries.FindIndex(computer => computer.Id == id);
        if (index >= 0)
            entries[index] = entries[index] with
            {
                Name = entries[index].Name.Length == 0 && numeric is not null ? numeric.Name : entries[index].Name,
                Favorite = entries[index].Favorite || numeric?.Favorite == true,
                LastConnected = connectedAt
            };
        else if (numeric is not null)
            entries.Add(numeric with { Id = id, LastConnected = connectedAt });
        else if (entries.Count < Capacity)
            entries.Add(new Computer(id, "", LastConnected: connectedAt));
        else
            throw new InvalidOperationException("Adresboek vol. Verwijder een computer om nieuwe verbindingen op te slaan.");

        Write(entries);
    }

    public void ToggleFavorite(string id)
    {
        List<Computer> entries = Read();
        int index = entries.FindIndex(computer => computer.Id == id);
        if (index < 0)
            return;

        entries[index] = entries[index] with { Favorite = !entries[index].Favorite };
        Write(entries);
    }

    public void Delete(string id)
    {
        List<Computer> entries = Read();
        entries.RemoveAll(computer => computer.Id == id);
        Write(entries);
    }

    private void Write(List<Computer> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

internal sealed class MainWindow : Form
{
    private static readonly Color Background = Color.FromArgb(17, 17, 19);
    private static readonly Color PanelColor = Color.FromArgb(35, 34, 38);
    private static readonly Color Ink = Color.FromArgb(250, 248, 249);
    private static readonly Color Accent = Color.FromArgb(255, 110, 116);
    private readonly AddressBook book;
    private readonly InternetRelay relay;
    private readonly PasswordReceiver? receiver;
    private readonly PasswordStore? passwordStore;
    private bool closing, drained;
    private readonly Label availability = new() { AutoSize = true, MaximumSize = new Size(480, 0) };
    private readonly TextBox id = Input("AngryDesk-ID", 50);
    private readonly TextBox name = Input("Computernaam (optioneel)", 80);
    private readonly TextBox search = Input("Zoek op naam of ID", 80);
    private readonly RadioButton recent = ViewButton("Recent", selected: true);
    private readonly RadioButton favorites = ViewButton("Favorieten");
    private readonly RadioButton allComputers = ViewButton("Alle computers");
    private readonly ListBox computers = new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None,
        BackColor = PanelColor, ForeColor = Ink
    };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(540, 0) };

    public MainWindow(AddressBook book, string? deviceId, InternetRelay relay)
    {
        this.book = book;
        this.relay = relay;
        Text = $"AngryDesk {AppRole.DisplayName} {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(880, 560);
        MinimumSize = new Size(730, 500);
        Font = new Font("Segoe UI", 10);
        BackColor = Background;
        ForeColor = Ink;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 2, RowCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var brand = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        using var logoData = typeof(MainWindow).Assembly.GetManifestResourceStream("AngryDesk.Brand.Logo");
        if (logoData is not null)
        {
            using var reader = new StreamReader(logoData);
            using var imageData = new MemoryStream(Convert.FromBase64String(reader.ReadToEnd()));
            using var source = Image.FromStream(imageData);
            var logo = new Bitmap(source);
            var branding = new PictureBox
            {
                Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(46, 46),
                AccessibleName = "AngryDesk-logo"
            };
            branding.Disposed += (_, _) => logo.Dispose();
            brand.Controls.Add(branding);
        }
        var title = Caption("AngryDesk " + AppRole.DisplayName, 24);
        title.MaximumSize = Size.Empty;
        brand.Controls.Add(title);
        header.Controls.Add(brand, 0, 0);
        header.Controls.Add(ActionButton("Instellingen", () => ShowSettings(deviceId)), 1, 0);
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);

        var session = Card();
        session.Controls.Add(Caption("Deze computer", 16));
        TextBox identity = Input("", 50);
        identity.ReadOnly = true;
        string? deviceNumber = Guid.TryParseExact(deviceId, "D", out Guid device)
            ? DeviceIdentity.DisplayNumber(device) : null;
        identity.Text = deviceNumber is null ? "Apparaatnummer niet beschikbaar" : FormatNumber(deviceNumber);
        identity.ForeColor = Accent;
        session.Controls.Add(identity);
        var copy = ActionButton("Kopieer apparaatnummer", () => Clipboard.SetText(deviceNumber!));
        copy.Enabled = deviceNumber is not null;
        session.Controls.Add(copy);
        session.Controls.Add(Caption(AppRole.CanView ? "Verbinden" : "Scherm delen", 16));
        if (AppRole.CanView)
        {
            var code = Input("Pc-nummer of eenmalige code", 20);
            code.AccessibleName = "Pc-nummer of eenmalige code";
            session.Controls.Add(code);
            var connect = ActionButton("Verbinden", () =>
            {
                string value = code.Text.Replace(" ", "").Replace("-", "");
                ConnectTo(value, deviceId);
            }, primary: true);
            session.Controls.Add(connect);
            AcceptButton = connect;
        }
        if (AppRole.CanHost)
        {
            if (deviceNumber is not null)
            {
                passwordStore = new PasswordStore(book.DirectoryName, deviceNumber);
                receiver = new PasswordReceiver(this, device, message => availability.Text = message, relay);
                var requestPreference = Path.Combine(book.DirectoryName, "confirm-connections");
                var resume = ActionButton("Met vast wachtwoord beschikbaar maken", null);
                resume.Visible = false;
                session.Controls.Add(ActionButton("Wachtwoord instellen / wijzigen", () =>
                {
                    var profile = PasswordDialog.Ask(this, deviceNumber, setup: true);
                    if (profile is null) return;
                    passwordStore.Save(profile);
                    File.Delete(requestPreference);
                    resume.Text = "Met vast wachtwoord beschikbaar maken";
                    resume.Visible = true;
                    _ = receiver.SetAsync(profile);
                }, primary: true));
                var accessButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
                resume.Click += (_, _) => Run(() =>
                {
                    if (receiver.Enabled && !receiver.AcceptingRequests) return;
                    var profile = passwordStore.Load() ?? throw new InvalidOperationException("Stel eerst een wachtwoord in.");
                    if (profile.Access != SessionAccess.Control)
                    {
                        // The previous grant allowed viewing only. This local click authorizes control.
                        profile = profile with { Access = SessionAccess.Control };
                        passwordStore.Save(profile);
                        resume.Text = "Met vast wachtwoord beschikbaar maken";
                    }
                    File.Delete(requestPreference);
                    _ = receiver.SetAsync(profile);
                });
                accessButtons.Controls.Add(ActionButton("Verbindingsverzoeken ontvangen", () =>
                {
                    Directory.CreateDirectory(book.DirectoryName);
                    using (File.Open(requestPreference, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read)) { }
                    if (!receiver.Enabled || !receiver.AcceptingRequests) _ = receiver.SetAsync(null, requests: true);
                }));
                accessButtons.Controls.Add(resume);
                accessButtons.Controls.Add(ActionButton("Toegang uitzetten", () =>
                {
                    if (Directory.Exists(book.DirectoryName))
                    {
                        File.Delete(requestPreference);
                        passwordStore.Remove();
                    }
                    resume.Visible = false;
                    _ = receiver.SetAsync(null);
                    availability.Text = "Toegang uitgeschakeld.";
                }));
                session.Controls.Add(accessButtons);
                session.Controls.Add(availability);
                Shown += (_, _) =>
                {
                    try
                    {
                        if (File.Exists(requestPreference))
                        {
                            _ = receiver.SetAsync(null, requests: true);
                            var stored = passwordStore.Load();
                            resume.Visible = stored is not null;
                            if (stored?.Access == SessionAccess.View) resume.Text = "Bediening activeren";
                            return;
                        }
                        var profile = passwordStore.Load();
                        if (profile is null) { availability.Text = "Ontvang verbindingsverzoeken of stel een eigen wachtwoord in."; return; }
                        resume.Visible = true;
                        if (profile.Access == SessionAccess.Control) _ = receiver.SetAsync(profile);
                        else
                        {
                            resume.Text = "Bediening activeren";
                            availability.Text = "Je bestaande wachtwoord gaf alleen kijktoegang. Klik op ‘Bediening activeren’ om met dit wachtwoord ook muis en toetsenbord toe te staan.";
                        }
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
                    { availability.Text = "Wachtwoordtoegang is uit. Stel het wachtwoord opnieuw in."; }
                };
                FormClosing += async (_, e) =>
                {
                    if (drained) return;
                    e.Cancel = true;
                    if (closing) return;
                    if (e.CloseReason == CloseReason.UserClosing && receiver.Enabled)
                    {
                        var decision = ChooseClientCloseAction();
                        if (decision == DialogResult.Yes) WindowState = FormWindowState.Minimized;
                        if (decision != DialogResult.No) return;
                    }
                    closing = true;
                    Enabled = false;
                    await receiver.SetAsync(null);
                    drained = true;
                    Close();
                };
            }

        }
        session.Controls.Add(ActionButton("Videobellen", () =>
        {
            using var call = new VideoCallWindow();
            call.ShowDialog(this);
        }));
        root.Controls.Add(session, 0, 1);

        var address = Card();
        address.Controls.Add(Caption("Adresboek", 18));
        address.Controls.Add(search);
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        filters.Controls.AddRange([recent, favorites, allComputers]);
        address.Controls.Add(filters);
        address.Controls.Add(computers);
        address.Controls.Add(id);
        address.Controls.Add(name);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.Add(ActionButton("Opslaan", () =>
        {
            book.Save(id.Text, name.Text);
            allComputers.Checked = true;
            Reload();
        }, primary: true));
        actions.Controls.Add(ActionButton("Favoriet wisselen", () =>
        {
            if (computers.SelectedItem is Computer selected)
            {
                book.ToggleFavorite(selected.Id);
                Reload();
            }
        }));
        actions.Controls.Add(ActionButton("Verwijderen", () =>
        {
            if (computers.SelectedItem is Computer selected)
            {
                book.Delete(selected.Id);
                Reload();
                id.Clear();
                name.Clear();
            }
        }));
        address.Controls.Add(actions);
        address.Controls.Add(status);
        for (int row = 0; row < address.Controls.Count; row++)
            address.RowStyles.Add(row == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        if (AppRole.CanView)
            root.Controls.Add(address, 1, 1);
        else
            root.SetColumnSpan(session, 2);
        Controls.Add(root);

        search.TextChanged += (_, _) => Run(Reload);
        foreach (RadioButton view in new[] { recent, favorites, allComputers })
            view.CheckedChanged += (_, _) => { if (view.Checked) Run(Reload); };
        computers.SelectedIndexChanged += (_, _) =>
        {
            if (computers.SelectedItem is Computer selected)
            {
                id.Text = selected.Id;
                name.Text = selected.Name;
            }
        };
        if (AppRole.CanView)
        {
            computers.AccessibleName = "Opgeslagen pc’s. Klik om met wachtwoord te verbinden.";
            computers.MouseClick += (_, e) =>
            {
                int index = computers.IndexFromPoint(e.Location);
                if (e.Button == MouseButtons.Left && index >= 0 && computers.Items[index] is Computer pc)
                    Run(() => ConnectTo(pc.DisplayId, deviceId, pc.Id));
            };
            computers.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter || computers.SelectedItem is not Computer pc) return;
                e.SuppressKeyPress = true;
                Run(() => ConnectTo(pc.DisplayId, deviceId, pc.Id));
            };
            computers.DrawMode = DrawMode.OwnerDrawFixed;
            computers.ItemHeight = LogicalToDeviceUnits(47);
            computers.DrawItem += (_, e) =>
            {
                if (e.Index < 0 || computers.Items[e.Index] is not Computer pc) return;
                e.DrawBackground();
                var rect = Rectangle.Inflate(e.Bounds, -6, 0);
                rect.Height /= 2;
                TextRenderer.DrawText(e.Graphics, (pc.Favorite ? "★  " : "") + (pc.Name.Length == 0 ? "Pc " + FormatNumber(pc.DisplayId) : pc.Name),
                    e.Font, rect, e.ForeColor, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                rect.Y += rect.Height;
                TextRenderer.DrawText(e.Graphics, FormatNumber(pc.DisplayId), e.Font, rect, e.ForeColor, TextFormatFlags.VerticalCenter);
                e.DrawFocusRectangle();
            };
            Run(Reload);
        }
    }

    private DialogResult ChooseClientCloseAction()
    {
        using var dialog = new Form
        {
            Text = "AngryDesk – Cliënt sluiten", StartPosition = FormStartPosition.CenterParent,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false
        };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(400, 0),
            Text = "Wil je later opnieuw verbinding kunnen maken? Laat Cliënt op de taakbalk beschikbaar met de toegang die je hebt ingesteld." });
        var choices = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var keep = new Button { Text = "Beschikbaar blijven", AutoSize = true, DialogResult = DialogResult.Yes };
        var quit = new Button { Text = "Cliënt afsluiten", AutoSize = true, DialogResult = DialogResult.No };
        choices.Controls.AddRange([keep, quit]);
        panel.Controls.Add(choices);
        dialog.Controls.Add(panel);
        return dialog.ShowDialog(this);
    }

    private static string FormatNumber(string number) => PasswordKey.IsNumber(number)
        ? string.Join(" ", number[..3], number[3..6], number[6..9], number[9..]) : number;

    private void ConnectTo(string address, string? localId, string? savedId = null)
    {
        RequestedDevice? request = null;
        PasswordKey? key = null;
        if (PasswordKey.IsNumber(address))
        {
            Guid? expected = Guid.TryParse(savedId, out var guid) ? guid : null;
            var entered = PasswordDialog.AskToConnect(this, address, expected, out bool askOwner);
            if (askOwner) request = new RequestedDevice(address, expected);
            else if (entered is not null) key = entered.Key;
            else return;
        }
        else if (!Invitation.IsCode(address) || savedId is not null)
            throw new ArgumentException("Vul het vaste pc-nummer van 12 cijfers of de eenmalige code van 8 cijfers in.");
        using var window = new ScreenSessionWindow(localId, id => book.RecordConnection(id, DateTimeOffset.UtcNow), address, key, relay, request);
        window.ShowDialog(this);
        Reload();
    }

    private static TableLayoutPanel Card() => new()
    {
        ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(16),
        Margin = new Padding(4, 14, 8, 0), BackColor = PanelColor
    };

    private static RadioButton ViewButton(string text, bool selected = false)
    {
        var button = new RadioButton
        {
            Text = text, Checked = selected, AutoSize = true, Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat, BackColor = Background, ForeColor = Ink,
            Padding = new Padding(3, 1, 3, 1)
        };
        button.FlatAppearance.BorderColor = PanelColor;
        button.FlatAppearance.CheckedBackColor = Color.FromArgb(112, 37, 45);
        return button;
    }

    private static TextBox Input(string placeholder, int limit) => new()
    {
        Dock = DockStyle.Top, PlaceholderText = placeholder, MaxLength = limit,
        BackColor = Background, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle
    };

    private Label Caption(string text, float size = 10) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(290, 0),
        Font = new Font(Font.FontFamily, size, size > 10 ? FontStyle.Bold : FontStyle.Regular)
    };

    private Button ActionButton(string text, Action? action, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
            Padding = new Padding(8, 3, 8, 3),
            BackColor = primary ? Accent : Background, ForeColor = primary ? Background : Ink
        };
        button.FlatAppearance.BorderSize = 0;
        if (action is not null) button.Click += (_, _) => Run(action);
        return button;
    }

    private void ShowSettings(string? deviceId)
    {
        using var settings = new Form
        {
            Text = "AngryDesk · Instellingen", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(460, 320), BackColor = Background, ForeColor = Ink,
            Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false
        };
        var details = Card();
        details.Controls.Add(Caption("Identiteit", 16));
        var identity = Input("Apparaat-ID niet beschikbaar", 50);
        identity.ReadOnly = true;
        identity.Text = deviceId ?? "";
        details.Controls.Add(identity);
        details.Controls.Add(Caption("Toegang", 16));
        details.Controls.Add(Caption("Cliënt laat de eigenaar per verzoek toestemming geven of een eigen vast wachtwoord instellen."));
        details.Controls.Add(Caption("Verbinding", 16));
        details.Controls.Add(Caption("Na toestemming kan de helper via de versleutelde verbinding klikken en typen."));
        settings.Controls.Add(details);
        settings.ShowDialog(this);
    }

    private void Run(Action action)
    {
        status.Text = "";
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or JsonException or ArgumentException or InvalidOperationException or System.Security.Cryptography.CryptographicException
            or System.ComponentModel.Win32Exception)
        {
            status.Text = error.Message;
        }
    }

    private void Reload()
    {
        var entries = book.Read();
        computers.Items.Clear();
        string query = search.Text.Trim();
        foreach (Computer computer in entries.Where(computer =>
            (!recent.Checked || computer.LastConnected.HasValue) &&
            (!favorites.Checked || computer.Favorite) &&
            (computer.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             (computer.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
              computer.DisplayId.Contains(query, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(computer => recent.Checked ? computer.LastConnected : null)
            .ThenByDescending(computer => computer.Favorite).ThenBy(computer => computer.Name).ThenBy(computer => computer.Id))
            computers.Items.Add(computer);
        status.Text = computers.Items.Count == 0 && query.Length == 0 && recent.Checked
            ? "Je eerste geslaagde verbinding verschijnt hier automatisch."
            : $"{computers.Items.Count} zichtbaar · {entries.Count} van {AddressBook.Capacity} opgeslagen";
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--self-test", string diagnostics])
        {
            try
            {
                Environment.ExitCode = SelfTest.Run();
            }
            catch (Exception error)
            {
                File.WriteAllText(diagnostics, error.ToString());
                Environment.ExitCode = 7;
            }
            return;
        }

        using var mutex = new Mutex(true, @"Local\AngryDesk2.WindowsClient", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("AngryDesk is al geopend.", "AngryDesk");
            return;
        }

        ApplicationConfiguration.Initialize();
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AngryDesk");
        string? deviceId;
        try
        {
            string shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AngryDesk");
            deviceId = DeviceIdentity.LoadForMachine(shared, directory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            deviceId = null;
        }

        Application.Run(new MainWindow(new AddressBook(Path.Combine(directory, "address-book.json")), deviceId, InternetRelay.Default));
    }
}
