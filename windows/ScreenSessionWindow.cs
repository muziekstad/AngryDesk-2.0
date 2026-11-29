using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

internal sealed class ScreenSessionWindow : Form
{
    private const int MaxFrameBytes = 4 * 1024 * 1024;
    private const int TokenBytes = 32;
    private const byte SessionAcceptedWithIdentity = 2;
    private readonly Guid? localId;
    private readonly Action<Guid> recordConnection;
    private const string InternetPrefix = "AD2-";
    private readonly CheckBox internet = new() { Text = "Via internet", Checked = true, AutoSize = true };
    private readonly CheckBox localViewer = new() { Text = "Lokaal verbinden", AutoSize = true, Visible = AppRole.CanView };
    private readonly TextBox endpoint = new() { Dock = DockStyle.Top, PlaceholderText = "Lokaal IPv4-adres:poort" };
    private readonly TextBox invite = new() { Dock = DockStyle.Top, PlaceholderText = "16-cijferige internetcode", AccessibleName = "Tijdelijke uitnodiging", MaxLength = 132 };
    private readonly PictureBox screen = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label status = new() { Dock = DockStyle.Bottom, AutoSize = true };
    private readonly Button host = new() { Text = "Delen aanvragen", AutoSize = true };
    private readonly Button join = new() { Text = "Meekijken", AutoSize = true };
    private readonly Button stop = new() { Text = "Stoppen", AutoSize = true, Enabled = false };
    private readonly ComboBox displays = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ComboBox quality = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly Screen[] availableScreens = Screen.AllScreens;
    private CancellationTokenSource? session;

    public ScreenSessionWindow(string? deviceId, Action<Guid> recordConnection)
    {
        localId = Guid.TryParse(deviceId, out Guid parsed) && parsed != Guid.Empty ? parsed : null;
        this.recordConnection = recordConnection;
        Text = "AngryDesk – Schermsessie";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(840, 580);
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
        internet.Visible = AppRole.CanHost;
        endpoint.Visible = false;
        internet.CheckedChanged += (_, _) => endpoint.Visible = (AppRole.CanHost && !internet.Checked) || localViewer.Checked;
        localViewer.CheckedChanged += (_, _) =>
        {
            endpoint.Visible = localViewer.Checked || (AppRole.CanHost && !internet.Checked);
            invite.PlaceholderText = localViewer.Checked ? "Lokale uitnodiging" : "16-cijferige internetcode";
        };
        buttons.Controls.AddRange([host, join, stop, internet, localViewer, displays, quality]);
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
        Controls.AddRange([screen, status, buttons, endpoint, invite, heading]);
        if (AppRole.CanView)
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
        host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = false;
        stop.Enabled = true;
        internet.Enabled = false;
        localViewer.Enabled = false;
        try
        {
            await operation(cancellation.Token);
            status.Text = "Sessie beëindigd.";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Sessie gestopt of uitnodiging verlopen.";
        }
        catch (Exception error) when (error is IOException or SocketException or CryptographicException
            or System.Security.Authentication.AuthenticationException or Org.BouncyCastle.Crypto.CryptoException
            or System.Net.WebSockets.WebSocketException or ArgumentException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            status.Text = error.Message;
        }
        finally
        {
            session = null;
            host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = true;
            stop.Enabled = false;
            internet.Enabled = true;
            localViewer.Enabled = true;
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
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=angrydesk-peer", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(8));
        byte[] pfx = generated.Export(X509ContentType.Pfx);
        using var certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(pfx);
        bool overInternet = internet.Checked;
        string? shortCode = overInternet ? Invitation.CreateCode() : null;
        byte[] token = shortCode is null ? RandomNumberGenerator.GetBytes(TokenBytes) : Invitation.SessionToken(shortCode);
        byte[] pin = SessionTransport.Fingerprint(certificate);

        await using Stream connection = await AcceptConnectionAsync(shortCode, pin, token, cancellationToken);
        using var handshakeDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        if (shortCode is not null)
            await Invitation.AuthenticateAsync(connection, shortCode, pin, handshakeDeadline.Token);
        await using var stream = await SessionTransport.OpenHostAsync(connection, certificate, handshakeDeadline.Token);
        byte[] proof = new byte[TokenBytes];
        await stream.ReadExactlyAsync(proof, handshakeDeadline.Token);
        if (!CryptographicOperations.FixedTimeEquals(proof, token))
            throw new IOException("De uitnodiging klopt niet.");

        if (MessageBox.Show(this, overInternet ? "Scherm delen met de ontvanger van je internetuitnodiging?" : "Scherm delen met de computer die deze uitnodiging gebruikt?",
            "AngryDesk – Toestemming", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        invite.Clear();
        status.Text = "Scherm wordt gedeeld. Klik op Stoppen om direct te beëindigen.";
        await stream.WriteAsync(new byte[] { SessionAcceptedWithIdentity }, cancellationToken);
        await stream.WriteAsync(identity.ToByteArray(), cancellationToken);
        byte[] length = new byte[sizeof(int)];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Screen display = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == displayName)
                ?? throw new InvalidOperationException("Het gekozen beeldscherm is losgekoppeld.");
            byte[] frame = CaptureScreen(display.Bounds, width, jpegQuality);
            BinaryPrimitives.WriteInt32BigEndian(length, frame.Length);
            await stream.WriteAsync(length, cancellationToken);
            await stream.WriteAsync(frame, cancellationToken);
            await Task.Delay(350, cancellationToken);
        }
    }

    private async Task ViewAsync(CancellationToken cancellationToken)
    {
        string code = invite.Text.Trim();
        string numeric = code.Replace(" ", "").Replace("-", "");
        bool shortInvite = Invitation.IsCode(numeric);
        bool legacyInternet = code.StartsWith(InternetPrefix, StringComparison.OrdinalIgnoreCase);
        if (legacyInternet)
            code = code[InternetPrefix.Length..];
        if (!shortInvite && (code.Length != 128 || !code.All(Uri.IsHexDigit)))
            throw new ArgumentException("Vul de 16-cijferige internetcode of de volledige lokale uitnodiging in.");
        if (!shortInvite && !legacyInternet && !localViewer.Checked)
        {
            localViewer.Checked = true;
            throw new ArgumentException("Vul ook het lokale IPv4-adres met poort in.");
        }

        using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        byte[] token = shortInvite ? Invitation.SessionToken(numeric) : Convert.FromHexString(code[64..]);
        await using Stream connection = shortInvite
            ? await InternetRelay.JoinByCodeAsync(numeric, connectDeadline.Token)
            : legacyInternet ? await InternetRelay.JoinAsync(token, connectDeadline.Token)
            : await ConnectLocalAsync(connectDeadline.Token);
        byte[] pin = shortInvite ? await Invitation.AuthenticateAsync(connection, numeric, null, connectDeadline.Token)
            : Convert.FromHexString(code[..64]);
        await using var stream = await SessionTransport.OpenClientAsync(connection, pin, connectDeadline.Token);
        await stream.WriteAsync(token, connectDeadline.Token);
        status.Text = "Wachten op toestemming van de host.";
        byte[] accepted = new byte[1];
        await stream.ReadExactlyAsync(accepted, cancellationToken);
        if (accepted[0] is not (1 or SessionAcceptedWithIdentity))
            throw new IOException("De host heeft geen toestemming gegeven.");

        Guid remoteId = Guid.Empty;
        if (accepted[0] == SessionAcceptedWithIdentity)
        {
            byte[] identity = new byte[16];
            await stream.ReadExactlyAsync(identity, cancellationToken);
            remoteId = new Guid(identity);
            if (remoteId == Guid.Empty)
                throw new IOException("De host stuurde een ongeldige apparaat-ID.");
        }

        status.Text = remoteId == Guid.Empty
            ? "Schermsessie actief. Deze hostversie geeft geen apparaat-ID door."
            : "Schermsessie actief.";
        bool firstFrame = true;
        byte[] length = new byte[sizeof(int)];
        while (true)
        {
            await stream.ReadExactlyAsync(length, cancellationToken);
            int size = BinaryPrimitives.ReadInt32BigEndian(length);
            if (size is <= 0 or > MaxFrameBytes)
                throw new IOException("Ongeldige grootte van het schermbeeld.");

            byte[] frame = new byte[size];
            await stream.ReadExactlyAsync(frame, cancellationToken);
            using var bytes = new MemoryStream(frame, writable: false);
            using var decoded = Image.FromStream(bytes, useEmbeddedColorManagement: false, validateImageData: true);
            var previous = screen.Image;
            screen.Image = new Bitmap(decoded);
            previous?.Dispose();
            if (firstFrame && remoteId != Guid.Empty)
            {
                firstFrame = false;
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

    private async Task<Stream> AcceptConnectionAsync(string? shortCode, byte[] pin, byte[] token,
        CancellationToken cancellationToken)
    {
        string code = Convert.ToHexString(pin) + Convert.ToHexString(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        if (shortCode is not null)
        {
            status.Text = "Verbinding met de AngryDesk-relay wordt opgezet.";
            return await InternetRelay.OfferByCodeAsync(shortCode, () =>
            {
                invite.Text = shortCode[..4] + " " + shortCode[4..8] + " " + shortCode[8..12] + " " + shortCode[12..];
                status.Text = "Deel de internetuitnodiging via een vertrouwd kanaal.";
            }, deadline.Token);
        }

        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start(1);
        endpoint.Text = $"Lokaal IPv4-adres van deze pc:{((IPEndPoint)listener.LocalEndpoint).Port}";
        invite.Text = code;
        status.Text = "Deel het lokale IPv4-adres, de poort en de uitnodiging via een vertrouwd kanaal.";
        TcpClient client = await listener.AcceptTcpClientAsync(deadline.Token);
        return client.GetStream();
    }

    private async Task<Stream> ConnectLocalAsync(CancellationToken cancellationToken)
    {
        if (!IPEndPoint.TryParse(endpoint.Text.Trim(), out var target) ||
            target.AddressFamily != AddressFamily.InterNetwork || target.Port == 0)
            throw new ArgumentException("Vul een lokaal IPv4-adres met poort in voor deze uitnodiging.");

        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(target.Address, target.Port, cancellationToken);
            return client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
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
        if (buffer.Length > MaxFrameBytes)
            throw new IOException("Het schermbeeld is te groot.");
        return buffer.ToArray();
    }
}
