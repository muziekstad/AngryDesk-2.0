using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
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
                                var approval = await WaitFor(() => Open("AngryDesk – Verbindingsverzoek"));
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
                        await MinimizeRemoteApplicationAsync(view, Open("AngryDesk – Pc wordt bediend")!);
                        Button(Open("AngryDesk – Pc wordt bediend")!, "Sessie stoppen en pauzeren").PerformClick();
                        await WaitFor(() => host.Visible && view.Image is null ? host : null);
                        if (session.FormBorderStyle == FormBorderStyle.None || !Descendants(session).OfType<TextBox>().Any(t => t.Visible))
                            throw new Exception("The session did not return to the regular window after stopping.");
                        session.Close();
                        Console.WriteLine($"PASS Windows forms ({(request ? "fixed ID and local approval, no password" : migrate ? "existing password locally activated" : "new password without mode selector")}): full monitor, remote taskbar hit-test, F11, windowed layout, actual viewer click and typing, native remote minimize with continuing frames, local minimize and restore, host Stop");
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

    private static async Task MinimizeRemoteApplicationAsync(RemoteScreenView view, Form sharingBar)
    {
        // Use a separate application and message pump, as with the user's browser. Tracking a
        // non-client caption click enters a native modal loop until Windows receives button-up.
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(typeof(PasswordWindowTest).Assembly.Location);
        start.ArgumentList.Add("--caption-target");
        using var target = Process.Start(start) ?? throw new Exception("Could not launch the isolated caption target.");
        try
        {
            await WaitFor(() => { target.Refresh(); return target.MainWindowHandle != 0 ? target : null; });
            nint hwnd = target.MainWindowHandle;
            var desktop = Screen.PrimaryScreen!.Bounds;
            var area = Screen.PrimaryScreen.WorkingArea;
            int captionY = area.Top + SystemInformation.CaptionHeight / 2;
            var hits = new List<int>();
            for (int x = area.Right - 2; x > Math.Max(area.Left, area.Right - 300); x -= 2)
            {
                nint packed = (captionY << 16) | (x & 0xffff);
                if (SendMessage(hwnd, 0x0084, 0, packed) == 8) hits.Add(x); // WM_NCHITTEST, HTMINBUTTON
            }
            if (hits.Count == 0) throw new Exception("The native minimize button was not found.");
            var minus = new Point(hits[hits.Count / 2], captionY);
            if (sharingBar.Bounds.Contains(minus) || WindowFromPoint(minus) != hwnd)
                throw new Exception("Another window covers the target's minimize button.");

            Size frame = view.Image!.Size;
            float zoom = Math.Min((float)view.Width / frame.Width, (float)view.Height / frame.Height);
            int w = (int)(frame.Width * zoom), h = (int)(frame.Height * zoom);
            int vx = (view.Width - w) / 2 + (int)Math.Round((minus.X - desktop.Left) * (w - 1d) / (desktop.Width - 1));
            int vy = (view.Height - h) / 2 + (int)Math.Round((minus.Y - desktop.Top) * (h - 1d) / (desktop.Height - 1));
            nint point = (vy << 16) | (vx & 0xffff);
            // WM_MOUSEMOVE is coalesced in the viewer. Wait for a genuine pointer observation on
            // the shared desktop before pressing the actual Windows caption button.
            Point seen = Point.Empty;
            void Moved(object? sender, MouseEventArgs e) => seen = e.Location;
            view.MouseMove += Moved;
            try
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    PostMessage(view.Handle, 0x0200, 0, point);
                    await Task.Delay(100);
                    if (Math.Abs(Cursor.Position.X - minus.X) <= 2 && Math.Abs(Cursor.Position.Y - minus.Y) <= 2) break;
                }
                // Windows can legitimately clip the pointer for an inactive, synthetic viewer. The
                // click itself carries its absolute target; verify its native outcome independently.
                PostMessage(view.Handle, 0x0201, 1, point);
                await Task.Delay(120);
                PostMessage(view.Handle, 0x0202, 0, point);
                try { await WaitFor(() => IsIconic(hwnd) ? target : null); }
                catch (TimeoutException e)
                {
                    throw new Exception($"Native minimize failed. desktop={desktop}, frame={frame.Width}x{frame.Height}, " +
                        $"viewer={view.ClientSize}, viewerVisible={view.Visible}, sent=({vx},{vy}), received={seen}, " +
                        $"expectedPointer={minus}, actualPointer={Cursor.Position}, bar={sharingBar.Bounds}, " +
                        $"target={hwnd}, atTarget={WindowFromPoint(minus)}, atPointer={WindowFromPoint(Cursor.Position)}", e);
                }
            }
            finally { view.MouseMove -= Moved; }
            var afterMinimize = view.Image;
            await WaitFor(() => sharingBar.Visible && view.Image is not null && !ReferenceEquals(afterMinimize, view.Image) ? view : null);
        }
        finally
        {
            if (!target.HasExited)
            {
                target.CloseMainWindow();
                if (!target.WaitForExit(2000)) target.Kill(entireProcessTree: true);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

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
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
