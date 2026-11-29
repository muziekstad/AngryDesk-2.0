using System.ComponentModel;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;

namespace AngryDesk;

// Owned by the interactive client form. All lifecycle changes run on its UI thread.
internal sealed class PasswordReceiver(Form owner, Guid identity, Action<string> status, InternetRelay relay, Action<Form>? editAccess = null)
{
    private CancellationTokenSource? cancellation;
    private Task running = Task.CompletedTask;
    internal bool Enabled => cancellation is not null;

    internal Task SetAsync(PasswordProfile? profile)
    {
        cancellation?.Cancel();
        var next = profile is null ? null : new CancellationTokenSource();
        cancellation = next;
        Task previous = running;
        running = ChangeAsync(previous, next, profile);
        return profile is null ? running : Task.CompletedTask;
    }

    private async Task ChangeAsync(Task previous, CancellationTokenSource? next, PasswordProfile? profile)
    {
        await Task.Yield();
        await previous;
        if (next is null || profile is null) return;
        using (next)
        {
            try { await ListenAsync(profile, next.Token); }
            catch (OperationCanceledException) when (next.IsCancellationRequested) { }
            catch (Exception ex) { status("Wachtwoordtoegang is gestopt. " + ex.Message); }
            finally { if (ReferenceEquals(cancellation, next)) cancellation = null; }
        }
    }

    private async Task ListenAsync(PasswordProfile profile, CancellationToken token)
    {
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            bool registered = false, paired = false, granted = false;
            bool restoreOwner = false;
            Form? indicator = null;
            var display = Screen.PrimaryScreen ?? throw new InvalidOperationException("Geen beeldscherm beschikbaar.");
            string displayName = display.DeviceName;
            Rectangle Bounds() => Screen.AllScreens.FirstOrDefault(s => s.DeviceName == displayName)?.Bounds
                ?? throw new InvalidOperationException("Het gedeelde beeldscherm is losgekoppeld.");
            Button? stop = null;
            var desktop = new WindowsDesktopInput(Bounds, blocked =>
            {
                if (stop is not null) stop.Text = blocked ? "Windows blokkeert invoer · Stoppen" : "Sessie stoppen en pauzeren";
            });
            try
            {
                status("Wachtwoordtoegang wordt aangemeld…");
                await ScreenSession.ShareAsync(relay, profile.Key.Number, identity, () =>
                {
                    registered = true;
                    status(profile.Access == SessionAccess.Control ? "Beschikbaar via pc-nummer en wachtwoord · Muis en toetsenbord toegestaan."
                        : "Beschikbaar via pc-nummer en wachtwoord · Alleen meekijken.");
                }, supportsControl =>
                {
                    token.ThrowIfCancellationRequested();
                    granted = true;
                    failures = 0;
                    bool canControl = supportsControl && profile.Access == SessionAccess.Control;
                    indicator = new Form
                    {
                        Text = canControl ? "AngryDesk – Pc wordt bediend" : "AngryDesk – Iemand kijkt mee",
                        TopMost = true, StartPosition = FormStartPosition.Manual,
                        FormBorderStyle = FormBorderStyle.FixedToolWindow, ClientSize = new Size(288, !canControl && editAccess is not null ? 78 : 42)
                    };
                    var area = display.WorkingArea;
                    indicator.Location = new Point(Math.Max(area.Left, area.Right - indicator.Width - 12), area.Top + 12);
                    stop = new Button { Dock = DockStyle.Fill, Text = "Sessie stoppen en pauzeren" };
                    stop.Click += (_, _) => Pause();
                    indicator.FormClosing += (_, e) => { if (!token.IsCancellationRequested) { e.Cancel = true; Pause(); } };
                    indicator.Controls.Add(stop);
                    if (!canControl && editAccess is not null)
                    {
                        var rights = new Button { Text = "Toegangsrechten", Dock = DockStyle.Top, Height = 34 };
                        rights.Click += (_, _) => editAccess(indicator);
                        indicator.Controls.Add(rights);
                    }
                    restoreOwner = owner.Visible;
                    owner.Hide();
                    indicator.Show();
                    return Task.FromResult(canControl ? SessionAccess.Control : SessionAccess.View);
                }, () => ScreenSessionWindow.CaptureScreen(Bounds(), 1600, 72), token,
                    profile.Access == SessionAccess.Control ? desktop.Apply : null, profile.Key, () => paired = true);
            }
            catch (Exception ex) when (ex is IOException or WebSocketException or CryptoException or CryptographicException
                or AuthenticationException or OperationCanceledException or Win32Exception or InvalidOperationException)
            {
                if (!token.IsCancellationRequested && paired && !granted)
                {
                    failures = Math.Min(6, failures + 1);
                    status("Aanmelding geweigerd. Even wachten voor een nieuwe poging.");
                }
                else if (!token.IsCancellationRequested && !registered)
                    status("De pc is nog niet bereikbaar. Cliënt probeert opnieuw verbinding te maken.");
            }
            finally
            {
                desktop.Dispose();
                indicator?.Dispose();
                if (restoreOwner && !owner.IsDisposed) owner.Show();
                // A private offer is single-use. Consume our own pending registration before replacing it.
                if (registered && !paired && token.IsCancellationRequested)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { using Stream discarded = await relay.JoinDeviceAsync(profile.Key, cleanup.Token); }
                    catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException) { }
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(failures > 0 ? 1 << failures : registered ? 0.3 : 3), token);
        }
    }

    private void Pause()
    {
        _ = SetAsync(null);
        status("Gepauzeerd. Kies ‘Beschikbaar maken’ om weer verbindingen toe te staan.");
    }
}
