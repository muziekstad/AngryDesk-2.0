using System.Text.Json;
using System.Text.RegularExpressions;

namespace AngryDesk;

internal record Computer(string Id, string Name)
{
    public override string ToString() => Name.Length == 0 ? Id : $"{Name} ({Id})";
}

internal sealed class AddressBook(string path)
{
    public const int Capacity = 500;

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
        Computer computer = new(id, name.Trim());
        if (index >= 0)
            entries[index] = computer;
        else if (entries.Count < Capacity)
            entries.Add(computer);
        else
            throw new InvalidOperationException("Het adresboek bevat al 500 computers.");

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
    private readonly AddressBook book;
    private readonly TextBox id = new() { Dock = DockStyle.Top, MaxLength = 50 };
    private readonly TextBox name = new() { Dock = DockStyle.Top, MaxLength = 80 };
    private readonly ListBox computers = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(540, 0) };

    public MainWindow(AddressBook book, string? deviceId)
    {
        this.book = book;
        Text = "AngryDesk 2.0";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 480);
        MinimumSize = new Size(550, 480);
        Font = new Font("Segoe UI", 11);
        BackColor = Color.FromArgb(16, 21, 30);
        ForeColor = Color.FromArgb(238, 243, 251);

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 11, Dock = DockStyle.Fill, Padding = new Padding(24)
        };
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(new RowStyle(row == 9 ? SizeType.Percent : SizeType.AutoSize, row == 9 ? 100 : 0));

        Label heading = Caption("AngryDesk 2.0");
        heading.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(Caption("Deze computer"), 0, 1);
        layout.Controls.Add(new TextBox
        {
            Text = deviceId ?? "Apparaat-ID kon niet worden geladen.",
            ReadOnly = true,
            Dock = DockStyle.Top
        }, 0, 2);
        layout.Controls.Add(Caption("AngryDesk-ID van de andere computer"), 0, 3);
        layout.Controls.Add(id, 0, 4);
        layout.Controls.Add(Caption("Computernaam (optioneel)"), 0, 5);
        layout.Controls.Add(name, 0, 6);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.Add(ActionButton("Opslaan", () => { book.Save(id.Text, name.Text); Reload(); }));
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
        actions.Controls.Add(ActionButton("Schermsessie", () => { using var window = new ScreenSessionWindow(); window.ShowDialog(this); }));
        layout.Controls.Add(actions, 0, 7);
        layout.Controls.Add(Caption("Adresboek"), 0, 8);
        layout.Controls.Add(computers, 0, 9);
        layout.Controls.Add(status, 0, 10);
        Controls.Add(layout);

        computers.SelectedIndexChanged += (_, _) =>
        {
            if (computers.SelectedItem is Computer selected)
            {
                id.Text = selected.Id;
                name.Text = selected.Name;
            }
        };
        Run(Reload);
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true };

    private Button ActionButton(string text, Action action)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(168, 206, 255), ForeColor = Color.FromArgb(19, 32, 57)
        };
        button.Click += (_, _) => Run(action);
        return button;
    }

    private void Run(Action action)
    {
        status.Text = "";
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or JsonException or ArgumentException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            status.Text = error.Message;
        }
    }

    private void Reload()
    {
        var entries = book.Read();
        computers.Items.Clear();
        foreach (Computer computer in entries.OrderBy(computer => computer.Name).ThenBy(computer => computer.Id))
            computers.Items.Add(computer);
        status.Text = $"{entries.Count} van {AddressBook.Capacity} computers opgeslagen.";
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
            deviceId = DeviceIdentity.LoadOrCreate(directory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            deviceId = null;
        }

        Application.Run(new MainWindow(new AddressBook(Path.Combine(directory, "address-book.json")), deviceId));
    }
}
