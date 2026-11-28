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
    private readonly TextBox endpoint = new() { Dock = DockStyle.Top, PlaceholderText = "Lokaal IPv4-adres:poort" };
    private readonly TextBox invite = new() { Dock = DockStyle.Top, PlaceholderText = "Tijdelijke uitnodiging", MaxLength = 128 };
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
        buttons.Controls.AddRange([host, join, stop, displays, quality]);
        Controls.AddRange([screen, status, buttons, invite, endpoint]);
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
            or System.Security.Authentication.AuthenticationException or ArgumentException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            status.Text = error.Message;
        }
        finally
        {
            session = null;
            host.Enabled = join.Enabled = displays.Enabled = quality.Enabled = true;
            stop.Enabled = false;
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
        byte[] token = RandomNumberGenerator.GetBytes(TokenBytes);
        byte[] pin = SessionTransport.Fingerprint(certificate);

        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start(1);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        endpoint.Text = $"Lokaal IPv4-adres van deze pc:{port}";
        invite.Text = Convert.ToHexString(pin) + Convert.ToHexString(token);
        status.Text = "Deel het lokale IPv4-adres, de poort en de uitnodiging via een vertrouwd kanaal.";

        using var acceptDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        acceptDeadline.CancelAfter(TimeSpan.FromMinutes(2));
        using TcpClient peer = await listener.AcceptTcpClientAsync(acceptDeadline.Token);
        listener.Stop();
        using var handshakeDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeDeadline.CancelAfter(TimeSpan.FromSeconds(12));
        await using var stream = await SessionTransport.OpenHostAsync(peer.GetStream(), certificate, handshakeDeadline.Token);
        byte[] proof = new byte[TokenBytes];
        await stream.ReadExactlyAsync(proof, handshakeDeadline.Token);
        if (!CryptographicOperations.FixedTimeEquals(proof, token))
            throw new IOException("De uitnodiging klopt niet.");

        if (MessageBox.Show(this, $"Scherm delen met {peer.Client.RemoteEndPoint}?",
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
        if (!IPEndPoint.TryParse(endpoint.Text.Trim(), out var target) ||
            target.AddressFamily != AddressFamily.InterNetwork || target.Port == 0)
            throw new ArgumentException("Vul een lokaal IPv4-adres met poort in.");

        string code = invite.Text.Trim();
        if (code.Length != 128 || !code.All(Uri.IsHexDigit))
            throw new ArgumentException("Vul de volledige uitnodiging van de host in.");

        using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectDeadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var peer = new TcpClient(AddressFamily.InterNetwork);
        await peer.ConnectAsync(target.Address, target.Port, connectDeadline.Token);
        await using var stream = await SessionTransport.OpenClientAsync(peer.GetStream(),
            Convert.FromHexString(code[..64]), connectDeadline.Token);
        await stream.WriteAsync(Convert.FromHexString(code[64..]), connectDeadline.Token);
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
