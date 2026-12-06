using System.ComponentModel;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;

namespace AngryDesk;

// Owned by the interactive client form. All lifecycle changes run on its UI thread.
internal sealed class PasswordReceiver(Form owner, Guid identity, Action<string> status, InternetRelay relay)
{
    private CancellationTokenSource? cancellation;
    private Task running = Task.CompletedTask;
    internal bool Enabled => cancellation is not null;
    internal bool AcceptingRequests { get; private set; }

    internal Task SetAsync(PasswordProfile? profile, bool requests = false)
    {
        if (profile is not null && profile.Access != SessionAccess.Control)
            throw new InvalidOperationException("Activeer bediening op de gedeelde pc om deze beschikbaar te maken.");
        cancellation?.Cancel();
        AcceptingRequests = requests;
        var next = profile is null && !requests ? null : new CancellationTokenSource();
        cancellation = next;
        Task previous = running;
        running = ChangeAsync(previous, next, profile);
        return next is null ? running : Task.CompletedTask;
    }

    private async Task ChangeAsync(Task previous, CancellationTokenSource? next, PasswordProfile? profile)
    {
        await Task.Yield();
        await previous;
        if (next is null) return;
        using (next)
        {
            try { await ListenAsync(profile, next.Token); }
            catch (OperationCanceledException) when (next.IsCancellationRequested) { }
            catch (Exception ex) { status("Wachtwoordtoegang is gestopt. " + ex.Message); }
            finally { if (ReferenceEquals(cancellation, next)) cancellation = null; }
        }
    }

    private async Task ListenAsync(PasswordProfile? profile, CancellationToken token)
    {
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            using var visit = CancellationTokenSource.CreateLinkedTokenSource(token);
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
                status("Pc wordt aangemeld…");
                await ScreenSession.ShareAsync(relay, DeviceIdentity.DisplayNumber(identity), identity, () =>
                {
                    registered = true;
                    status(profile is null ? "Beschikbaar voor verbindingsverzoeken. Jij beslist bij elk verzoek." : "Beschikbaar via pc-nummer en wachtwoord · Bediening toegestaan.");
                }, supportsControl =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!supportsControl) throw new IOException("Werk AngryDesk Hoofd bij om deze pc te bedienen.");
                    granted = true;
                    failures = 0;
                    indicator = new Form
                    {
                        Text = "AngryDesk – Pc wordt bediend",
                        TopMost = true, StartPosition = FormStartPosition.Manual,
                        FormBorderStyle = FormBorderStyle.FixedSingle, MinimizeBox = true, MaximizeBox = false,
                        ShowInTaskbar = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
                    };
                    var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
                    var endVisit = new Button { AutoSize = true, Text = "Sessie beëindigen" };
                    endVisit.Click += (_, _) => visit.Cancel();
                    stop = new Button { AutoSize = true, Text = "Sessie stoppen en pauzeren" };
                    stop.Click += (_, _) => Pause();
                    indicator.FormClosing += (_, e) => { if (!token.IsCancellationRequested) { e.Cancel = true; visit.Cancel(); } };
                    actions.Controls.AddRange([endVisit, stop]);
                    indicator.Controls.Add(actions);
                    indicator.Shown += (_, _) => ScreenSessionWindow.PositionSharingBar(indicator, display.WorkingArea);
                    restoreOwner = owner.Visible;
                    owner.Hide();
                    indicator.Show();
                    return Task.FromResult(SessionAccess.Control);
                }, () => ScreenSessionWindow.CaptureScreen(Bounds(), 1600, 72), visit.Token,
                    desktop.Apply, profile?.Key, () => paired = true,
                    profile is null ? (code, ct) => ConnectionApproval.AskAsync(owner, code, ct) : null);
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
                    try { using Stream discarded = profile is null ? await relay.JoinRequestAsync(DeviceIdentity.DisplayNumber(identity), cleanup.Token) : await relay.JoinDeviceAsync(profile.Key, cleanup.Token); }
                    catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException) { }
                }
            }
            if (granted) continue; // Immediately offer the same fixed ID after an authenticated session ends.
            await Task.Delay(TimeSpan.FromSeconds(failures > 0 ? 1 << failures : registered ? 0.3 : 3), token);
        }
    }

    private void Pause()
    {
        _ = SetAsync(null);
        status("Gepauzeerd. Kies op Cliënt opnieuw hoe je verbinding wilt toestaan.");
    }
}
