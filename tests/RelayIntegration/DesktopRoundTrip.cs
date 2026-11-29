using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows.Forms;
using AngryDesk;

internal static class DesktopRoundTrip
{
    internal static Task RunAsync(InternetRelay relay, bool withPassword = false)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                using var form = new Form { Text = "AngryDesk local input test", TopMost = true,
                    StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(360, 180) };
                using var field = new TextBox { Left = 20, Top = 20, Width = 280 };
                using var light = new Panel { Left = 20, Top = 85, Size = new Size(250, 60), BackColor = Color.Red };
                int clicks = 0;
                field.MouseDown += (_, _) => { clicks++; light.BackColor = Color.Blue; };
                field.TextChanged += (_, _) =>
                {
                    if (field.Text.Equals("a", StringComparison.OrdinalIgnoreCase)) light.BackColor = Color.Lime;
                };
                form.Controls.AddRange([field, light]);
                form.Shown += async (_, _) =>
                {
                    try
                    {
                        form.Activate();
                        await ExerciseAsync(relay, form, field, light, withPassword);
                        if (clicks != 1 || !field.Text.Equals("a", StringComparison.OrdinalIgnoreCase))
                            throw new Exception($"The Windows text box did not receive exactly one click and key (clicks={clicks}).");
                        done.TrySetResult();
                    }
                    catch (Exception ex) { done.TrySetException(ex); }
                    finally { form.Close(); }
                };
                Application.Run(form);
            }
            catch (Exception ex) { done.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(50));
    }

    private static async Task ExerciseAsync(InternetRelay relay, Form form, TextBox field, Panel light, bool withPassword)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var hostStop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        using var viewStop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restoredDesktop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inputs = Channel.CreateBounded<DesktopInput>(32);
        var desktop = Screen.FromControl(form).Bounds;
        using var hardware = new WindowsDesktopInput(() => desktop);
        using var viewer = new RemoteScreenView { Size = new Size(690, 530) };
        _ = viewer.Handle;
        string code = Invitation.CreateCode();
        var identity = Guid.NewGuid();
        string number = DeviceIdentity.DisplayNumber(identity);
        string password = Guid.NewGuid().ToString("N");
        using var receiverOwner = new Form();
        var receiver = new PasswordReceiver(receiverOwner, identity, message =>
        {
            if (message.StartsWith("Beschikbaar via", StringComparison.Ordinal)) registered.TrySetResult();
        }, relay);
        var previousPointer = Cursor.Position;
        int phase = 0, frames = 0;
        var shortcut = new List<DesktopInput>();
        var receivedShortcut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool observingShortcut = false;
        bool consent = false, granted = false;
        Task host;
        if (withPassword)
        {
            await receiver.SetAsync(new PasswordProfile(PasswordKey.Derive(number, password), SessionAccess.Control));
            host = Task.Delay(Timeout.Infinite, hostStop.Token);
        }
        else host = ScreenSession.ShareAsync(relay, code, identity, registered.SetResult, supported =>
        {
            if (!supported) throw new Exception("Windows TLS did not negotiate control mode.");
            consent = true;
            return Task.FromResult(SessionAccess.Control);
        }, () => ScreenSessionWindow.CaptureScreen(desktop, Math.Min(1280, desktop.Width), 85), hostStop.Token, input =>
        {
            if (observingShortcut)
            {
                // Inspect the authenticated command without minimizing both roles on this shared CI desktop.
                shortcut.Add(input);
                if (shortcut.Count == 5) receivedShortcut.TrySetResult();
                return;
            }
            if (!consent) throw new Exception("Input before consent.");
            if ((input.Action is InputAction.KeyDown or InputAction.KeyUp) && (!field.Focused || !form.ContainsFocus))
                throw new Exception("Input test's own text field did not acquire focus.");
            hardware.Apply(input);
        });
        await registered.Task.WaitAsync(deadline.Token);
        Task view = ScreenSession.ViewAsync(relay, code, () => { }, (id, control) =>
        {
            if (id != identity || !control) throw new Exception("Missing peer identity or control grant.");
            granted = true;
        }, frame =>
        {
            if (!granted) throw new Exception("Frame before consent.");
            viewer.DisplayFrame(frame);
            if (frames++ == 0)
                viewer.EnableInput(inputs.Writer, () => throw new Exception("Test input queue full."));
            using var rendered = new Bitmap(viewer.Width, viewer.Height);
            viewer.DrawToBitmap(rendered, viewer.ClientRectangle);
            Point pixel = InViewer(light.PointToScreen(new Point(40, 25)));
            Color color = rendered.GetPixel(pixel.X, pixel.Y);
            if (phase == 0 && color.R > 190 && color.G < 60 && color.B < 60)
            {
                phase = 1;
                Point click = InViewer(field.PointToScreen(new Point(40, field.Height / 2)));
                nint point = (click.Y << 16) | click.X;
                SendMessage(viewer.Handle, 0x0201, 1, point); // WM_LBUTTONDOWN/UP on the viewer widget
                SendMessage(viewer.Handle, 0x0202, 0, point);
            }
            else if (phase == 1 && color.B > 190 && color.R < 60 && color.G < 60)
            {
                phase = 2;
                SendMessage(viewer.Handle, 0x0100, (int)Keys.A, 1); // WM_KEYDOWN/UP on the viewer widget
                SendMessage(viewer.Handle, 0x0101, (int)Keys.A, unchecked((int)0xc0000001));
            }
            else if (phase == 2 && color.G > 190 && color.R < 60 && color.B < 60)
                changed.TrySetResult();
            else if (phase == 3 && color.G > 190 && color.R < 60 && color.B < 60)
                restoredDesktop.TrySetResult();
        }, viewStop.Token, inputs.Reader, withPassword ? PasswordKey.Derive(number, password, identity) : null);
        try
        {
            Task first = await Task.WhenAny(changed.Task, host, view).WaitAsync(deadline.Token);
            await first;
            if (first != changed.Task) throw new Exception("Session closed before the viewer received the changed desktop.");
            // An offscreen viewer keeps the helper and target from competing for native
            // focus and mouse capture on this single Windows runner.
            await CaptionTarget.MinimizeAsync(viewer, InViewer, desktop, async () =>
            {
                phase = 3;
                await restoredDesktop.Task.WaitAsync(deadline.Token);
            }, deadline.Token);
            Console.WriteLine("PASS remote native minimize and restored underlying desktop rendered over the same session");
            if (!withPassword)
            {
                observingShortcut = true;
                viewer.ShowRemoteDesktop();
                await receivedShortcut.Task.WaitAsync(deadline.Token);
                DesktopInput[] expected = [new(InputAction.ReleaseAll), new(InputAction.KeyDown, Value: (short)Keys.LWin),
                    new(InputAction.KeyDown, Value: (short)Keys.D), new(InputAction.KeyUp, Value: (short)Keys.D),
                    new(InputAction.KeyUp, Value: (short)Keys.LWin)];
                if (!shortcut.SequenceEqual(expected)) throw new Exception("Incorrect remote Show Desktop command.");
                Console.WriteLine("PASS remote Show Desktop key sequence received inside the control session");
            }
            Console.WriteLine($"PASS {(withPassword ? "saved PC + password" : "one-time invitation")}, real Windows desktop capture, viewer click, host text entry, changed JPEG rendered ({frames} frames)");
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
        {
            throw new Exception($"Desktop round-trip timed out, phase={phase}, frames={frames}, interactive={Environment.UserInteractive}", ex);
        }
        finally
        {
            viewer.DisableInput();
            if (withPassword) await receiver.SetAsync(null);
            hostStop.Cancel();
            viewStop.Cancel();
            try { await Task.WhenAll(host, view); }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException) { }
            Cursor.Position = previousPointer;
        }

        Point InViewer(Point hostPoint)
        {
            var image = viewer.Image!;
            float zoom = Math.Min((float)viewer.Width / image.Width, (float)viewer.Height / image.Height);
            int w = (int)(image.Width * zoom), h = (int)(image.Height * zoom);
            return new Point((viewer.Width - w) / 2 + (int)Math.Round((hostPoint.X - desktop.Left) * (w - 1d) / (desktop.Width - 1)),
                (viewer.Height - h) / 2 + (int)Math.Round((hostPoint.Y - desktop.Top) * (h - 1d) / (desktop.Height - 1)));
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
}
