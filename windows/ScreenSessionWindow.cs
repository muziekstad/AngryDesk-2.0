using System.Drawing.Imaging;
using System.Threading.Channels;
using System.Security.Cryptography;

namespace AngryDesk;

internal sealed partial class ScreenSessionWindow : Form
{
    private readonly Guid? localId;
    private readonly InternetRelay relay;
    private readonly PasswordKey? password;
    private readonly RequestedDevice? requested;
    private readonly Action<Guid> recordConnection;
    private readonly TextBox invite = new() { Dock = DockStyle.Top, PlaceholderText = "8-cijferige internetcode", AccessibleName = "Tijdelijke uitnodiging", MaxLength = 9 };
    private readonly RemoteScreenView screen = new();
    private readonly Label status = new() { Dock = DockStyle.Bottom, AutoSize = true };
    private readonly Button host = new() { Text = "Nieuwe code", AutoSize = true };
    private readonly Button join = new() { Text = "Verbinden", AutoSize = true };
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
    private readonly Button back = new() { Text = "Terug naar adresboek", AutoSize = true, Visible = false };
    private bool closeAfterSession;
    private CancellationTokenSource? session;

    public ScreenSessionWindow(string? deviceId, Action<Guid> recordConnection, string? initialCode = null, PasswordKey? password = null, InternetRelay? relay = null, RequestedDevice? requested = null)
    {
        this.relay = relay ?? InternetRelay.Default;
        localId = Guid.TryParse(deviceId, out Guid parsed) && parsed != Guid.Empty ? parsed : null;
        this.recordConnection = recordConnection;
        this.password = password;
        this.requested = requested;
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
        buttons.Controls.AddRange([host, join, back, stop, displays, quality]);
        back.Click += (_, _) => Close();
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
            Text = password is not null || requested is not null ? "Pc-nummer" : AppRole.CanView ? "Uitnodiging van de delende pc" : "Deel je scherm",
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 8, 0, 5)
        };
        var connectionFields = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        connectionFields.Controls.AddRange([buttons, invite, heading]);
        sessionPanel.Controls.AddRange([screen, sessionNotice, status, connectionFields]);
        SetUpViewerToolbar(connectionFields);
        Controls.AddRange([sessionPanel, stopSharing]);
        stopSharing.Click += (_, _) => session?.Cancel();
        if (initialCode is not null || password is not null)
        {
            invite.MaxLength = password is null && requested is null ? 9 : 16;
            invite.Text = password?.Number ?? initialCode;
            invite.ReadOnly = password is not null || requested is not null;
            Shown += async (_, _) => await RunAsync(ViewAsync);
        }
        else if (AppRole.CanHost)
            Shown += async (_, _) => await RunAsync(ShareAsync);
        else if (AppRole.CanView)
            Shown += (_, _) => invite.Focus();
        host.Click += async (_, _) => await RunAsync(ShareAsync);
        join.Click += async (_, _) => await RunAsync(ViewAsync);
        stop.Click += (_, _) => { if (password is not null || requested is not null) Close(); else session?.Cancel(); };
        FormClosing += (_, eventArgs) =>
        {
            if (session is null)
                return;
            eventArgs.Cancel = true;
            closeAfterSession = true;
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
            screen.DisableInput();
            EndViewerPresentation();
            session = null;
            RestoreSessionWindow();
            host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = true;
            stop.Enabled = false;
            if (password is not null || requested is not null)
            {
                join.Visible = false;
                back.Visible = true;
                invite.Text = password?.Number ?? requested!.Number;
            }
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
            if (password is null && requested is null) invite.Clear();
            // Closing a modal session must return control to the address book after transport cleanup.
            if (closeAfterSession && !IsDisposed) BeginInvoke((Action)Close);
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
        Rectangle DisplayBounds() => Screen.AllScreens.FirstOrDefault(item => item.DeviceName == displayName)?.Bounds
            ?? throw new InvalidOperationException("Het gekozen beeldscherm is losgekoppeld.");
        using var desktopInput = new WindowsDesktopInput(DisplayBounds, blocked =>
            stopSharing.Text = blocked ? "Windows blokkeert invoer · Stoppen" : "Bediening en delen stoppen");
        string code = Invitation.CreateCode();
        status.Text = "Verbinding met de AngryDesk-relay wordt opgezet.";
        await ScreenSession.ShareAsync(relay, code, identity, () =>
        {
            invite.Text = code[..4] + " " + code[4..];
            status.Text = "Deel de internetuitnodiging via een vertrouwd kanaal.";
        }, supported =>
        {
            SessionAccess access = AskPermission(supported);
            if (access != SessionAccess.Deny)
            {
                invite.Clear();
                ShowSharingBar(Screen.FromControl(this).WorkingArea);
                if (access == SessionAccess.Control)
                {
                    Text = "AngryDesk – Pc wordt bediend";
                    stopSharing.Text = "Bediening en delen stoppen";
                }
            }
            return Task.FromResult(access);
        }, () => CaptureScreen(DisplayBounds(), width, jpegQuality), cancellationToken, desktopInput.Apply);
    }

    private SessionAccess AskPermission(bool supportsControl)
    {
        if (!supportsControl)
            throw new IOException("Deze helper ondersteunt geen bediening. Werk AngryDesk Hoofd bij en verbind opnieuw.");
        var allow = new TaskDialogButton("Overname toestaan");
        var decline = new TaskDialogButton("Weigeren");
        var page = new TaskDialogPage
        {
            Caption = "AngryDesk – Toestemming", Heading = "Mag de helper deze pc overnemen?",
            Text = "De helper ziet je scherm en kan klikken en typen. Je kunt de sessie op elk moment stoppen.",
            AllowCancel = true, DefaultButton = decline
        };
        page.Buttons.Add(allow);
        page.Buttons.Add(decline);
        return TaskDialog.ShowDialog(this, page) == allow ? SessionAccess.Control : SessionAccess.Deny;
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
        PositionSharingBar(this, workingArea);
        TopMost = true;
        stopSharing.Focus();
    }

    internal static void PositionSharingBar(Form bar, Rectangle workingArea)
    {
        // Keep the application's minimize, maximize and close buttons and the taskbar reachable.
        int margin = bar.LogicalToDeviceUnits(10);
        bar.Location = new Point(workingArea.Left + Math.Min(margin, Math.Max(0, workingArea.Width - bar.Width)),
            workingArea.Top + Math.Max(0, (workingArea.Height - bar.Height) / 2));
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
        stopSharing.Text = "Delen stoppen";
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
        var inputs = Channel.CreateBounded<DesktopInput>(new BoundedChannelOptions(128)
        {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        status.Text = "Verbinden met de delende pc…";
        try
        {
            await ScreenSession.ViewAsync(relay, code,
                () => status.Text = password is null ? "Wachten op toestemming van de delende pc…" : "Wachtwoord geverifieerd. Verbinding opzetten…",
                (id, control) =>
                {
                    if (!control)
                        throw new IOException("Cliënt heeft geen bediening toegestaan. Werk de gedeelde pc bij en klik daar zo nodig op ‘Bediening activeren’. Verbind daarna opnieuw.");
                    remoteId = id;
                    accepted = true;
                    invite.Clear();
                    sessionNotice.Visible = false;
                    screen.Visible = true;
                    status.Text = "Toestemming ontvangen. Wachten op het eerste beeld…";
                }, ReceiveFrame, cancellationToken, inputs.Reader, password, requested, comparison =>
                {
                    screen.Visible = false;
                    sessionNotice.Text = "Geef deze controlecode door aan de eigenaar van de pc." + Environment.NewLine + comparison;
                    sessionNotice.Visible = true;
                });
        }
        catch (Org.BouncyCastle.Crypto.CryptoException error) when (password is not null)
        {
            throw new IOException("Aanmelding mislukt. Controleer het pc-nummer en wachtwoord.", error);
        }
        catch (Exception error) when (error is EndOfStreamException or System.Net.WebSockets.WebSocketException ||
            error is IOException { InnerException: System.Net.WebSockets.WebSocketException })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requested is not null && !accepted)
                throw new IOException("Het verzoek is niet aangenomen. Laat de eigenaar op Cliënt ‘Verbindingsverzoeken ontvangen’ kiezen en stuur een nieuw verzoek.", error);
            string reason = (accepted, firstFrame, error) switch
            {
                (false, _, _) when password is not null => "Aanmelding mislukt. Controleer het wachtwoord en of Cliënt beschikbaar is.",
                (false, _, _) => "De verbinding is gesloten voordat de schermdeling begon.",
                (true, true, _) => "De verbinding is gesloten voordat het eerste beeld compleet was.",
                (_, _, EndOfStreamException { InnerException: EndOfStreamException }) =>
                    "De verbinding viel weg tijdens het ontvangen van een schermbeeld.",
                _ => "De schermdeling is beëindigd of de verbinding is weggevallen."
            };
            if (password is not null && !accepted)
                throw new IOException("Deze pc is niet beschikbaar of de wachtwoordaanmelding is niet gelukt. Controleer of Cliënt open en beschikbaar is.", error);
            throw new IOException(reason + Environment.NewLine + (password is null && requested is null
                ? "Klik op de delende pc op ‘Nieuwe code’. Vul die code hier in en kies ‘Verbinden’."
                : "Kies ‘Terug naar adresboek’ en klik opnieuw op de pc."), error);
        }

        finally
        {
            screen.DisableInput();
            inputs.Writer.TryComplete();
        }

        void ReceiveFrame(byte[] frame)
        {
            screen.DisplayFrame(frame);
            if (firstFrame)
            {
                firstFrame = false;
                BeginViewerPresentation();
                screen.EnableInput(inputs.Writer, () => session?.Cancel());
                Text = "AngryDesk – Bediening actief";
                status.Text = "Bediening actief. Klik in het beeld om de andere pc te bedienen.";
                if (remoteId == Guid.Empty)
                    return;
                try
                {
                    recordConnection(remoteId);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    System.Text.Json.JsonException or InvalidOperationException)
                {
                    status.Visible = true;
                    status.Text = $"Schermsessie actief. Opslaan mislukt: {error.Message}";
                }
            }
        }
    }

    internal static byte[] CaptureScreen(Rectangle source, int width, long quality)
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
