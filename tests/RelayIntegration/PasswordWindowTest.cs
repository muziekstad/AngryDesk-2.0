using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
using AngryDesk;

internal static class PasswordWindowTest
{
    internal static Task RunAsync(InternetRelay relay, bool migrate = false, bool request = false)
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
                var profileStore = new PasswordStore(Path.Combine(folder, "host"), DeviceIdentity.DisplayNumber(hostId));
                if (migrate) profileStore.Save(new PasswordProfile(PasswordKey.Derive(DeviceIdentity.DisplayNumber(hostId), secret), SessionAccess.View));
                using var host = new MainWindow(new AddressBook(Path.Combine(folder, "host", "address-book.json")), hostId.ToString(), relay);
                using var helper = new MainWindow(book, Guid.NewGuid().ToString(), relay);
                helper.Shown += async (_, _) =>
                {
                    try
                    {
                        host.Show();
                        if (request)
                            Button(host, "Verbindingsverzoeken ontvangen").PerformClick();
                        else if (migrate)
                        {
                            var activate = await WaitFor(() => Descendants(host).OfType<Button>().FirstOrDefault(b => b.Visible && b.Text == "Bediening activeren"));
                            if (profileStore.Load()?.Access != SessionAccess.View) throw new Exception("Existing grant changed before local activation.");
                            activate.PerformClick();
                        }
                        else
                        {
                            host.BeginInvoke(() => Button(host, "Wachtwoord instellen / wijzigen").PerformClick());
                            Form setup = await WaitFor(() => Open("AngryDesk – Wachtwoord instellen"));
                            var fields = Descendants(setup).OfType<TextBox>().ToArray();
                            if (fields.Length != 2 || fields.Any(f => !f.UseSystemPasswordChar) || Descendants(setup).Any(c => c is RadioButton or CheckBox))
                                throw new Exception("Expected masked setup without a mode selector.");
                            foreach (var field in fields) field.Text = secret;
                            Button(setup, "Opslaan en bediening toestaan").PerformClick();
                        }
                        await WaitFor(() => Descendants(host).OfType<Label>().FirstOrDefault(l => l.Text.StartsWith(request ? "Beschikbaar voor verbindingsverzoeken" : "Beschikbaar via")));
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
                            if (request) Button(prompt, "Verzoek sturen").PerformClick();
                            else { entry.Text = secret; Button(prompt, "Verbinden").PerformClick(); }
                            var session = await WaitFor(() => Application.OpenForms.OfType<ScreenSessionWindow>().FirstOrDefault());
                            if (request)
                            {
                                var approval = await WaitFor(() => Open("AngryDesk – Verbindingsverzoek") is { Visible: true } dialog ? dialog : null);
                                string fingerprint = Descendants(approval).OfType<TextBox>().Single().Text;
                                await WaitFor(() => Descendants(session).OfType<Label>().FirstOrDefault(l => l.Visible && l.Text.Contains(fingerprint)));
                                if (fingerprint.Replace(" ", "").Length != 24 || Descendants(session).OfType<RemoteScreenView>().Any(v => v.Image is not null))
                                    throw new Exception("Missing comparison or frame before local approval.");
                                Button(approval, "Verbinding toestaan").PerformClick();
                            }
                            var view = await WaitFor(() => Descendants(session).OfType<RemoteScreenView>()
                                .FirstOrDefault(v => v.Visible && v.Image is { Width: > 100, Height: > 100 }));
                            return (session, view);
                        }

                        var (session, view) = await Connect();
                        if (book.Read().Single().LastConnected < DateTimeOffset.UtcNow.AddMinutes(-2) || (!request && profileStore.Load()?.Access != SessionAccess.Control) || (request && profileStore.Load() is not null))
                            throw new Exception("Expected the authorized control session to be recorded.");
                        await WaitFor(() => Open("AngryDesk – Pc wordt bediend"));
                        if (!view.TabStop) throw new Exception("Viewer input disabled despite the host's control grant.");
                        session.Activate();
                        view.Focus();
                        Rectangle monitor = Screen.FromControl(session).Bounds;
                        if (session.FormBorderStyle != FormBorderStyle.None || view.RectangleToScreen(view.ClientRectangle) != monitor ||
                            Descendants(session).OfType<TextBox>().Any(t => t.Visible))
                            throw new Exception("The shared desktop did not fill the monitor, or the connection fields remained visible.");
                        var taskbarPoint = new Point(monitor.Left + monitor.Width / 3, monitor.Bottom - 8);
                        if (WindowFromPoint(taskbarPoint) != view.Handle)
                            throw new Exception("The local taskbar or another control intercepted the remote taskbar area.");

                        // A real F11 press must be local. Auto-repeat may not switch the window back.
                        PostMessage(view.Handle, 0x0100, (int)Keys.F11, 1);
                        PostMessage(view.Handle, 0x0100, (int)Keys.F11, 0x40000001);
                        PostMessage(view.Handle, 0x0101, (int)Keys.F11, unchecked((int)0xc0000001));
                        await WaitFor(() => session.FormBorderStyle != FormBorderStyle.None ? session : null);
                        if (view.RectangleToScreen(view.ClientRectangle) != session.RectangleToScreen(session.ClientRectangle))
                            throw new Exception("Setup fields took space in windowed presentation.");
                        Button(session, "Hoofd minimaliseren").PerformClick();
                        var beforeMinimize = view.Image;
                        await WaitFor(() => session.WindowState == FormWindowState.Minimized && view.Image is not null &&
                            !ReferenceEquals(beforeMinimize, view.Image) ? view : null);
                        session.WindowState = FormWindowState.Normal;
                        session.Activate();
                        // Reveal the toolbar if the local window was minimized for longer than its timeout.
                        PostMessage(view.Handle, 0x0200, 0, view.Width / 2);
                        await WaitFor(() => Button(session, "Volledig scherm (F11)").Visible ? session : null);
                        Button(session, "Volledig scherm (F11)").PerformClick();
                        await WaitFor(() => view.RectangleToScreen(view.ClientRectangle) == monitor ? view : null);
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
                            void ClickRemote(Point remote)
                            {
                                int x = (view.Width - w) / 2 + (int)Math.Round((remote.X - desktop.X) * (w - 1d) / (desktop.Width - 1));
                                int y = (view.Height - h) / 2 + (int)Math.Round((remote.Y - desktop.Y) * (h - 1d) / (desktop.Height - 1));
                                nint point = (y << 16) | (x & 0xffff);
                                PostMessage(view.Handle, 0x0201, 1, point);
                                PostMessage(view.Handle, 0x0202, 0, point);
                            }
                            ClickRemote(dest);
                            await WaitFor(() => clicks == 1 && field.Focused ? field : null);
                            PostMessage(view.Handle, 0x0100, (int)Keys.A, 1);
                            PostMessage(view.Handle, 0x0101, (int)Keys.A, unchecked((int)0xc0000001));
                            await WaitFor(() => field.Text.Equals("a", StringComparison.OrdinalIgnoreCase) ? field : null);
                        }
                        var sharingBar = Open("AngryDesk – Pc wordt bediend")!;
                        if (sharingBar.Top <= monitor.Top + SystemInformation.CaptionHeight)
                            throw new Exception("The host stop window covers the title bar of a maximized application.");
                        if (migrate)
                        {
                            PostMessage(view.Handle, 0x0200, 0, view.Width / 2);
                            await WaitFor(() => Button(session, "Sessie stoppen").Visible ? session : null);
                            Button(session, "Sessie stoppen").PerformClick();
                        }
                        else PostMessage(session.Handle, 0x0010, 0, 0); // WM_CLOSE, a single click on X
                        await WaitFor(() => session.IsDisposed && helper.Enabled ? helper : null);

                        // Immediately reopen the same saved PC. Connect re-enters the password or checks
                        // a fresh request and waits for local consent before expecting the next frame.
                        (session, view) = await Connect();
                        var activeIndicator = Open("AngryDesk – Pc wordt bediend")!;
                        if (!activeIndicator.ShowInTaskbar || !activeIndicator.MinimizeBox ||
                            activeIndicator.FormBorderStyle != FormBorderStyle.FixedSingle)
                            throw new Exception("The host session window has no native minimize button or taskbar entry.");
                        PostMessage(activeIndicator.Handle, 0x0112, 0xF020, 0); // WM_SYSCOMMAND / SC_MINIMIZE
                        await WaitFor(() => activeIndicator.WindowState == FormWindowState.Minimized ? activeIndicator : null);
                        var minimizedFrame = view.Image;
                        await WaitFor(() => view.Image is not null && !ReferenceEquals(minimizedFrame, view.Image) ? view : null);
                        PostMessage(activeIndicator.Handle, 0x0112, 0xF120, 0); // SC_RESTORE
                        await WaitFor(() => activeIndicator.WindowState == FormWindowState.Normal &&
                            Button(activeIndicator, "Sessie beëindigen").Visible ? activeIndicator : null);
                        if (request) PostMessage(activeIndicator.Handle, 0x0010, 0, 0);
                        else Button(activeIndicator, "Sessie beëindigen").PerformClick();
                        await WaitFor(() => view.Image is null && Button(session, "Terug naar adresboek").Visible ? session : null);
                        Button(session, "Terug naar adresboek").PerformClick();
                        await WaitFor(() => session.IsDisposed && helper.Enabled ? helper : null);

                        host.BeginInvoke((Action)host.Close);
                        var closeChoice = await WaitFor(() => Open("AngryDesk – Cliënt sluiten"));
                        Button(closeChoice, "Beschikbaar blijven").PerformClick();
                        await WaitFor(() => host.WindowState == FormWindowState.Minimized ? host : null);
                        (session, view) = await Connect();
                        Button(Open("AngryDesk – Pc wordt bediend")!, "Sessie stoppen en pauzeren").PerformClick();
                        await WaitFor(() => host.Visible && view.Image is null ? host : null);
                        if (session.FormBorderStyle == FormBorderStyle.None || !Descendants(session).OfType<TextBox>().Any(t => t.Visible))
                            throw new Exception("The session did not return to the regular window after stopping.");
                        Button(session, "Terug naar adresboek").PerformClick();
                        await WaitFor(() => session.IsDisposed && helper.Enabled ? helper : null);
                        var paused = Descendants(host).OfType<Label>().Any(l => l.Text.StartsWith("Gepauzeerd."));
                        if (!paused) throw new Exception("Local pause was lost after the last session.");
                        Console.WriteLine("PASS three authenticated sessions on one device ID, viewer close, host end, available on taskbar, explicit host pause");
                        Console.WriteLine($"PASS Windows forms ({(request ? "fixed ID and local approval, no password" : migrate ? "existing password locally activated" : "new password without mode selector")}): full monitor, remote taskbar hit-test, F11, windowed layout, actual viewer click and typing, unobstructed host title bar, local minimize and restore, host Stop");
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
        return result.Task.WaitAsync(TimeSpan.FromSeconds(105));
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

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
