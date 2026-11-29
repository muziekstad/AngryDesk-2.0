using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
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
                        Button(setup, "Opslaan en beschikbaar maken").PerformClick();
                        if (setup.DialogResult == DialogResult.OK) throw new Exception("Access was granted before choosing a mode.");
                        Descendants(setup).OfType<RadioButton>().Single(r => r.Text == "Alleen meekijken").Checked = true;
                        Button(setup, "Opslaan en beschikbaar maken").PerformClick();
                        await WaitFor(() => Descendants(host).OfType<Label>().FirstOrDefault(l => l.Text.StartsWith("Beschikbaar via")));
                        async Task<(ScreenSessionWindow session, RemoteScreenView view)> Connect()
                        {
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
                            return (session, view);
                        }

                        var (session, view) = await Connect();
                        if (view.TabStop || book.Read().Single().LastConnected < DateTimeOffset.UtcNow.AddMinutes(-2))
                            throw new Exception("Expected an authenticated view-only session.");
                        var indicator = await WaitFor(() => Open("AngryDesk – Iemand kijkt mee"));
                        indicator.BeginInvoke(() => Button(indicator, "Toegangsrechten").PerformClick());
                        var rights = await WaitFor(() => Open("AngryDesk – Toegangsrechten"));
                        Descendants(rights).OfType<RadioButton>().Single(r => r.Text == "Muis en toetsenbord toestaan").Checked = true;
                        Button(rights, "Rechten opslaan").PerformClick();
                        await WaitFor(() => host.Visible && view.Image is null ? host : null);
                        session.Close();
                        await WaitFor(() => Descendants(host).OfType<Label>().FirstOrDefault(l =>
                            l.Text.Contains("Beschikbaar via") && l.Text.Contains("toegestaan")));
                        (session, view) = await Connect(); // uses the same secret and the same saved contact
                        await WaitFor(() => Open("AngryDesk – Pc wordt bediend"));
                        if (!view.TabStop) throw new Exception("Viewer input disabled despite the host's control grant.");
                        using (var target = new Form { StartPosition = FormStartPosition.CenterScreen,
                            ClientSize = new Size(320, 160), TopMost = true, Text = "Isolated input target" })
                        {
                            var field = new TextBox { Left = 30, Top = 40, Width = 210 };
                            int clicks = 0;
                            field.MouseDown += (_, _) => clicks++;
                            target.Controls.Add(field);
                            target.Show();
                            target.Activate();
                            await Task.Yield();
                            var desktop = Screen.PrimaryScreen!.Bounds;
                            var dest = field.PointToScreen(new Point(20, field.Height / 2));
                            var image = view.Image!;
                            double zoom = Math.Min((double)view.Width / image.Width, (double)view.Height / image.Height);
                            int w = (int)(image.Width * zoom), h = (int)(image.Height * zoom);
                            int x = (view.Width - w) / 2 + (int)Math.Round((dest.X - desktop.X) * (w - 1d) / (desktop.Width - 1));
                            int y = (view.Height - h) / 2 + (int)Math.Round((dest.Y - desktop.Y) * (h - 1d) / (desktop.Height - 1));
                            var point = (nint)((y << 16) | x);
                            PostMessage(view.Handle, 0x0201, 1, point);
                            PostMessage(view.Handle, 0x0202, 0, point);
                            await WaitFor(() => clicks == 1 && field.Focused ? field : null);
                            PostMessage(view.Handle, 0x0100, (int)Keys.A, 1);
                            PostMessage(view.Handle, 0x0101, (int)Keys.A, unchecked((int)0xc0000001));
                            await WaitFor(() => field.Text.Equals("a", StringComparison.OrdinalIgnoreCase) ? field : null);
                        }
                        Button(Open("AngryDesk – Pc wordt bediend")!, "Sessie stoppen en pauzeren").PerformClick();
                        await WaitFor(() => host.Visible && view.Image is null ? host : null);
                        session.Close();
                        Console.WriteLine("PASS actual Windows forms: view only, change rights on host, reconnect with same password, real mouse click and typing, host Stop");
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
