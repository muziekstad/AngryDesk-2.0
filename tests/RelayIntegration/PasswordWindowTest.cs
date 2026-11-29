using System.Runtime.InteropServices;
using System.Windows.Forms;
using AngryDesk;

internal static class PasswordWindowTest
{
    internal static Task RunAsync(InternetRelay relay)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            string folder = Directory.CreateTempSubdirectory().FullName;
            try
            {
                var hostId = Guid.NewGuid();
                string secret = Guid.NewGuid().ToString("N");
                var book = new AddressBook(Path.Combine(folder, "viewer", "address-book.json"));
                book.RecordConnection(hostId, DateTimeOffset.UtcNow.AddDays(-1));
                book.Save(hostId.ToString(), "Werk-pc");
                using var host = new MainWindow(new AddressBook(Path.Combine(folder, "host", "address-book.json")), hostId.ToString(), relay);
                using var helper = new MainWindow(book, Guid.NewGuid().ToString(), relay);
                helper.Shown += async (_, _) =>
                {
                    try
                    {
                        host.Show();
                        host.BeginInvoke(() => Button(host, "Wachtwoord instellen / wijzigen").PerformClick());
                        Form setup = await WaitFor(() => Open("AngryDesk – Wachtwoord instellen"));
                        var fields = Descendants(setup).OfType<TextBox>().ToArray();
                        if (fields.Length != 2 || fields.Any(f => !f.UseSystemPasswordChar)) throw new Exception("Unmasked password setup.");
                        foreach (var field in fields) field.Text = secret;
                        Button(setup, "Opslaan en beschikbaar maken").PerformClick(); // default grant: view
                        await WaitFor(() => Descendants(host).OfType<Label>().FirstOrDefault(l => l.Text.StartsWith("Beschikbaar via")));
                        helper.Activate();
                        var list = Descendants(helper).OfType<ListBox>().Single();
                        if (list.Items.Count != 1 || !list.Visible) throw new Exception("Saved PC missing from Recent.");
                        var row = list.GetItemRectangle(0);
                        nint point = ((row.Top + row.Height / 2) << 16) | (row.Left + 12);
                        if (!PostMessage(list.Handle, 0x0201, 1, point) || !PostMessage(list.Handle, 0x0202, 0, point))
                            throw new Exception("Could not click the saved PC row.");
                        Form prompt = await WaitFor(() => Open("AngryDesk – Verbinden"));
                        var entry = Descendants(prompt).OfType<TextBox>().Single();
                        if (!entry.UseSystemPasswordChar || entry.TextLength != 0) throw new Exception("Unexpected saved viewer credential.");
                        entry.Text = secret;
                        Button(prompt, "Verbinden").PerformClick();
                        var session = await WaitFor(() => Application.OpenForms.OfType<ScreenSessionWindow>().FirstOrDefault());
                        var view = await WaitFor(() => Descendants(session).OfType<RemoteScreenView>()
                            .FirstOrDefault(v => v.Visible && v.Image is { Width: > 100, Height: > 100 }));
                        if (book.Read().Single().LastConnected < DateTimeOffset.UtcNow.AddMinutes(-2))
                            throw new Exception("A real frame did not update Recent.");
                        var indicator = await WaitFor(() => Open("AngryDesk – Iemand kijkt mee"));
                        Button(indicator, "Sessie stoppen en pauzeren").PerformClick();
                        await WaitFor(() => host.Visible && view.Image is null ? host : null);
                        session.Close();
                        Console.WriteLine("PASS Windows UI: set masked password on Client, click saved PC once, enter password, visible image, stop on Client");
                        result.TrySetResult();
                    }
                    catch (Exception e) { result.TrySetException(e); }
                    finally { Application.ExitThread(); }
                };
                Application.Run(helper);
            }
            catch (Exception e) { result.TrySetException(e); }
            finally { Directory.Delete(folder, recursive: true); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromSeconds(75));
    }

    private static Form? Open(string title) => Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == title);
    private static Button Button(Control form, string text) => Descendants(form).OfType<Button>().Single(b => b.Text == text);
    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static async Task<T> WaitFor<T>(Func<T?> read, [System.Runtime.CompilerServices.CallerArgumentExpression("read")] string? state = null) where T : class
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        while (true)
        {
            if (read() is T value) return value;
            try { await Task.Delay(60, timeout.Token); }
            catch (OperationCanceledException) { throw new TimeoutException("Windows UI did not reach " + state); }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
