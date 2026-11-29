using System.Drawing.Imaging;
using System.Security.Cryptography;

namespace AngryDesk;

internal sealed class ScreenSessionWindow : Form
{
    private readonly Guid? localId;
    private readonly Action<Guid> recordConnection;
    private readonly TextBox invite = new() { Dock = DockStyle.Top, PlaceholderText = "8-cijferige internetcode", AccessibleName = "Tijdelijke uitnodiging", MaxLength = 9 };
    private readonly PictureBox screen = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label status = new() { Dock = DockStyle.Bottom, AutoSize = true };
    private readonly Button host = new() { Text = "Nieuwe code", AutoSize = true };
    private readonly Button join = new() { Text = "Meekijken", AutoSize = true };
    private readonly Button stop = new() { Text = "Stoppen", AutoSize = true, Enabled = false };
    private readonly ComboBox displays = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ComboBox quality = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly Screen[] availableScreens = Screen.AllScreens;
    private readonly Panel sessionPanel = new() { Dock = DockStyle.Fill };
    private readonly Button stopSharing = new() { Text = "Delen stoppen", Dock = DockStyle.Fill, Visible = false };
    private Rectangle? setupBounds;
    private FormWindowState setupState;
    private readonly Label sessionNotice = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(16),
        Visible = false, AccessibleName = "Verbindingsstatus"
    };
    private CancellationTokenSource? session;

    public ScreenSessionWindow(string? deviceId, Action<Guid> recordConnection, string? initialCode = null)
    {
        localId = Guid.TryParse(deviceId, out Guid parsed) && parsed != Guid.Empty ? parsed : null;
        this.recordConnection = recordConnection;
        Text = "AngryDesk – Schermsessie";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = AppRole.CanView ? new Size(840, 580) : new Size(760, 140);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        for (int index = 0; index < availableScreens.Length; index++)
        {
            Rectangle bounds = availableScreens[index].Bounds;
            displays.Items.Add($"Scherm {index + 1} ({bounds.Width} × {bounds.Height})");
        }
        displays.AccessibleName = "Te delen beeldscherm";
        displays.SelectedIndex = Array.FindIndex(availableScreens, display => display.Primary);
        quality.AccessibleName = "Beeldkwaliteit";
        quality.Items.AddRange(["Compact", "Standaard", "Scherp"]);
        quality.SelectedIndex = 1;
        host.Visible = displays.Visible = quality.Visible = AppRole.CanHost;
        join.Visible = AppRole.CanView;
        buttons.Controls.AddRange([host, join, stop, displays, quality]);
        var copyInvite = new Button { Text = "Kopieer uitnodiging", AutoSize = true, Visible = AppRole.CanHost };
        copyInvite.Enabled = false;
        invite.TextChanged += (_, _) => copyInvite.Enabled = invite.TextLength > 0;
        copyInvite.Click += (_, _) =>
        {
            if (invite.TextLength == 0)
                return;
            try { Clipboard.SetText(invite.Text); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                invite.SelectAll();
                status.Text = "Selecteer en kopieer de uitnodiging handmatig.";
            }
        };
        buttons.Controls.Add(copyInvite);
        var heading = new Label
        {
            Text = AppRole.CanView ? "Uitnodiging van de delende pc" : "Deel je scherm",
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 8, 0, 5)
        };
        sessionPanel.Controls.AddRange([screen, sessionNotice, status, buttons, invite, heading]);
        Controls.AddRange([sessionPanel, stopSharing]);
        stopSharing.Click += (_, _) => session?.Cancel();
        if (initialCode is not null)
        {
            invite.Text = initialCode;
            Shown += async (_, _) => await RunAsync(ViewAsync);
        }
        else if (AppRole.CanHost)
            Shown += async (_, _) => await RunAsync(ShareAsync);
        else if (AppRole.CanView)
            Shown += (_, _) => invite.Focus();
        host.Click += async (_, _) => await RunAsync(ShareAsync);
        join.Click += async (_, _) => await RunAsync(ViewAsync);
        stop.Click += (_, _) => session?.Cancel();
        FormClosing += (_, eventArgs) =>
        {
            if (session is null)
                return;
            eventArgs.Cancel = true;
            session.Cancel();
        };
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation)
    {
        using var cancellation = new CancellationTokenSource();
        session = cancellation;
        sessionNotice.Visible = false;
        screen.Visible = true;
        host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = false;
        stop.Enabled = true;
        try
        {
            await operation(cancellation.Token);
            status.Text = "Sessie beëindigd.";
        }
        catch (OperationCanceledException)
        {
            status.Text = cancellation.IsCancellationRequested
                ? "Je hebt de sessie gestopt." : "De verbinding is verlopen. Vraag een nieuwe uitnodiging.";
        }
        catch (Exception error) when (error is IOException or CryptographicException
            or System.Security.Authentication.AuthenticationException or Org.BouncyCastle.Crypto.CryptoException
            or System.Net.WebSockets.WebSocketException or ArgumentException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            status.Text = error.Message;
        }
        finally
        {
            session = null;
            RestoreSessionWindow();
            host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = true;
            stop.Enabled = false;
            if (AppRole.CanView)
            {
                screen.Visible = false;
                sessionNotice.Text = status.Text;
                sessionNotice.Visible = true;
                status.Text = "";
            }
            var previous = screen.Image;
            screen.Image = null;
            previous?.Dispose();
            invite.Clear();
        }
    }

    private async Task ShareAsync(CancellationToken cancellationToken)
    {
        if (displays.SelectedIndex < 0)
            throw new InvalidOperationException("Kies een aangesloten beeldscherm.");
        string displayName = availableScreens[displays.SelectedIndex].DeviceName;
        (int width, long jpegQuality) = quality.SelectedIndex switch
        {
            0 => (1024, 55L),
            2 => (1920, 88L),
            _ => (1600, 72L)
        };
        Guid identity = localId ?? throw new InvalidOperationException("Apparaat-ID ontbreekt. Scherm delen is niet beschikbaar.");
        string code = Invitation.CreateCode();
        status.Text = "Verbinding met de AngryDesk-relay wordt opgezet.";
        await ScreenSession.ShareAsync(InternetRelay.Default, code, identity, () =>
        {
            invite.Text = code[..4] + " " + code[4..];
            status.Text = "Deel de internetuitnodiging via een vertrouwd kanaal.";
        }, () =>
        {
            bool allowed = MessageBox.Show(this, "Scherm delen met de ontvanger van je internetuitnodiging?",
                "AngryDesk – Toestemming", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (allowed)
            {
                invite.Clear();
                ShowSharingBar(Screen.FromControl(this).WorkingArea);
            }
            return Task.FromResult(allowed);
        }, () =>
        {
            Screen display = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == displayName)
                ?? throw new InvalidOperationException("Het gekozen beeldscherm is losgekoppeld.");
            return CaptureScreen(display.Bounds, width, jpegQuality);
        }, cancellationToken);
    }

    internal void ShowSharingBar(Rectangle workingArea)
    {
        setupState = WindowState;
        setupBounds = setupState == FormWindowState.Normal ? Bounds : RestoreBounds;
        WindowState = FormWindowState.Normal;
        MaximizeBox = false;
        Text = "AngryDesk – Je deelt je scherm";
        sessionPanel.Visible = false;
        stopSharing.Visible = true;
        ClientSize = LogicalToDeviceUnits(new Size(230, 38));
        int margin = LogicalToDeviceUnits(10);
        Location = new Point(Math.Max(workingArea.Left, workingArea.Right - Width - margin),
            Math.Min(workingArea.Top + margin, Math.Max(workingArea.Top, workingArea.Bottom - Height)));
        TopMost = true;
        stopSharing.Focus();
    }

    internal void RestoreSessionWindow()
    {
        if (setupBounds is not Rectangle previous)
            return;

        setupBounds = null;
        TopMost = false;
        WindowState = FormWindowState.Normal;
        MaximizeBox = true;
        Text = "AngryDesk – Schermsessie";
        stopSharing.Visible = false;
        sessionPanel.Visible = true;
        Bounds = previous;
        WindowState = setupState;
    }

    private async Task ViewAsync(CancellationToken cancellationToken)
    {
        string code = invite.Text.Trim().Replace(" ", "").Replace("-", "");
        Guid remoteId = Guid.Empty;
        bool firstFrame = true;
        bool accepted = false;
        status.Text = "Verbinden met de delende pc…";
        try
        {
            await ScreenSession.ViewAsync(InternetRelay.Default, code,
                () => status.Text = "Wachten op toestemming van de delende pc…",
                id =>
                {
                    remoteId = id;
                    accepted = true;
                    invite.Clear();
                    status.Text = "Toestemming ontvangen. Wachten op het eerste beeld…";
                }, ReceiveFrame, cancellationToken);
        }
        catch (Exception error) when (error is EndOfStreamException or System.Net.WebSockets.WebSocketException ||
            error is IOException { InnerException: System.Net.WebSockets.WebSocketException })
        {
            cancellationToken.ThrowIfCancellationRequested();
            string reason = (accepted, firstFrame, error) switch
            {
                (false, _, _) => "De verbinding is gesloten voordat de schermdeling begon.",
                (true, true, _) => "De verbinding is gesloten voordat het eerste beeld compleet was.",
                (_, _, EndOfStreamException { InnerException: EndOfStreamException }) =>
                    "De verbinding viel weg tijdens het ontvangen van een schermbeeld.",
                _ => "De schermdeling is beëindigd of de verbinding is weggevallen."
            };
            throw new IOException(reason + Environment.NewLine +
                "Klik op de delende pc op ‘Nieuwe code’. Vul die code hier in en kies ‘Meekijken’.", error);
        }

        void ReceiveFrame(byte[] frame)
        {
            using var bytes = new MemoryStream(frame, writable: false);
            using var decoded = Image.FromStream(bytes, useEmbeddedColorManagement: false, validateImageData: true);
            var previous = screen.Image;
            screen.Image = new Bitmap(decoded);
            previous?.Dispose();
            if (firstFrame)
            {
                firstFrame = false;
                status.Text = remoteId == Guid.Empty
                    ? "Meekijken actief. Deze hostversie geeft geen apparaat-ID door." : "Meekijken actief.";
                if (remoteId == Guid.Empty)
                    return;
                try
                {
                    recordConnection(remoteId);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    System.Text.Json.JsonException or InvalidOperationException)
                {
                    status.Text = $"Schermsessie actief. Opslaan mislukt: {error.Message}";
                }
            }
        }
    }

    private static byte[] CaptureScreen(Rectangle source, int width, long quality)
    {
        using var capture = new Bitmap(source.Width, source.Height);
        using (Graphics graphics = Graphics.FromImage(capture))
            graphics.CopyFromScreen(source.Location, Point.Empty, source.Size);

        double scale = Math.Min(1d, (double)width / source.Width);
        using var resized = new Bitmap(capture, Math.Max(1, (int)(source.Width * scale)),
            Math.Max(1, (int)(source.Height * scale)));
        using var buffer = new MemoryStream();
        ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        resized.Save(buffer, jpeg, parameters);
        if (buffer.Length > ScreenSession.MaxFrameBytes)
            throw new IOException("Het schermbeeld is te groot.");
        return buffer.ToArray();
    }
}
