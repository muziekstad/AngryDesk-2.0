using System.Buffers.Binary;
using System.Threading.Channels;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

internal enum SessionAccess { Deny, View, Control }

internal sealed record RequestedDevice(string Number, Guid? ExpectedId);

internal static class ScreenSession
{
    internal const int MaxFrameBytes = 4 * 1024 * 1024;
    private const int TokenBytes = 32;
    private const byte SessionAcceptedWithIdentity = 2;

    private const byte SessionAcceptedWithControl = 3;

    internal static async Task ShareAsync(InternetRelay relay, string shortCode, Guid identity, Action registered,
        Func<bool, Task<SessionAccess>> requestConsent, Func<byte[]> captureFrame, CancellationToken cancellationToken,
        Action<DesktopInput>? applyInput = null, PasswordKey? password = null, Action? paired = null,
        Func<string, CancellationToken, Task<bool>>? approveRequest = null)
    {
        if (password is not null) password.VerifyPeer(identity);
        await using Stream connection = approveRequest is not null
            ? await relay.OfferRequestAsync(DeviceIdentity.DisplayNumber(identity), registered, cancellationToken)
            : password is null ? await AcceptConnectionAsync(relay, shortCode, registered, cancellationToken)
            : await relay.OfferDeviceAsync(password, registered, cancellationToken);
        paired?.Invoke();
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=angrydesk-peer", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(8));
        byte[] pfx = generated.Export(X509ContentType.Pfx);
        using var certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(pfx);
        byte[] pin = SessionTransport.Fingerprint(certificate);

        using var handshakeDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        if (approveRequest is not null) await connection.WriteAsync(pin, handshakeDeadline.Token);
        else if (password is null)
            await Invitation.AuthenticateAsync(connection, shortCode, pin, handshakeDeadline.Token);
        else
            await Invitation.AuthenticateSecretAsync(connection, password.PakeSecret(), pin, handshakeDeadline.Token);
        await using var stream = await SessionTransport.OpenHostAsync(connection, certificate, handshakeDeadline.Token,
            offerControl: applyInput is not null);
        if (approveRequest is not null)
        {
            // The helper has completed the peer TLS handshake before either end shows the comparison.
            byte[] ready = new byte[1];
            await stream.ReadExactlyAsync(ready, handshakeDeadline.Token);
            if (ready[0] != 1) throw new IOException("Ongeldig verbindingsverzoek.");
            using var decision = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            decision.CancelAfter(TimeSpan.FromSeconds(90));
            if (!await approveRequest(ComparisonCode(pin), decision.Token)) return;
            decision.Token.ThrowIfCancellationRequested();
        }
        else
        {
            byte[] proof = new byte[TokenBytes];
            await stream.ReadExactlyAsync(proof, handshakeDeadline.Token);
            if (!CryptographicOperations.FixedTimeEquals(proof, password?.SessionProof() ?? Invitation.SessionToken(shortCode)))
                throw new IOException("De uitnodiging klopt niet.");
        }

        bool negotiated = applyInput is not null && stream.NegotiatedApplicationProtocol == SessionTransport.ControlProtocol;
        SessionAccess access = await requestConsent(negotiated);
        if (access == SessionAccess.Deny) return;
        bool control = negotiated && access == SessionAccess.Control;
        cancellationToken.ThrowIfCancellationRequested();
        await stream.WriteAsync(new byte[] { control ? SessionAcceptedWithControl : SessionAcceptedWithIdentity }, cancellationToken);
        await stream.WriteAsync(identity.ToByteArray(), cancellationToken);
        if (control)
            await RunDuplexAsync(SendFramesAsync, ct => DesktopInput.ReceiveAsync(stream, applyInput!, ct), cancellationToken);
        else
            await SendFramesAsync(cancellationToken);

        async Task SendFramesAsync(CancellationToken ct)
        {
            byte[] length = new byte[sizeof(int)];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                byte[] frame = captureFrame();
                BinaryPrimitives.WriteInt32BigEndian(length, frame.Length);
                await stream.WriteAsync(length, ct);
                await stream.WriteAsync(frame, ct);
                await Task.Delay(control ? 90 : 350, ct);
            }
        }
    }

    internal static async Task ViewAsync(InternetRelay relay, string code, Action waitingForConsent,
        Action<Guid, bool> acceptedIdentity, Action<byte[]> receiveFrame, CancellationToken cancellationToken,
        ChannelReader<DesktopInput>? input = null, PasswordKey? password = null,
        RequestedDevice? requested = null, Action<string>? compare = null)
    {
        if (requested is not null && compare is null) throw new ArgumentException("De controlecode moet zichtbaar zijn.");
        if (requested is null && password is null && !Invitation.IsCode(code))
            throw new ArgumentException("Vul de 8-cijferige internetcode in.");

        using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        await using Stream connection = requested is not null ? await relay.JoinRequestAsync(requested.Number, connectDeadline.Token)
            : password is null ? await relay.JoinByCodeAsync(code, connectDeadline.Token)
            : await relay.JoinDeviceAsync(password, connectDeadline.Token);
        byte[] pin;
        if (requested is not null)
        {
            pin = new byte[SHA256.HashSizeInBytes];
            await connection.ReadExactlyAsync(pin, connectDeadline.Token);
        }
        else pin = password is null ? await Invitation.AuthenticateAsync(connection, code, null, connectDeadline.Token)
            : await Invitation.AuthenticateSecretAsync(connection, password.PakeSecret(), null, connectDeadline.Token);
        await using var stream = await SessionTransport.OpenClientAsync(connection, pin, connectDeadline.Token,
            offerControl: input is not null);
        if (requested is not null)
        {
            await stream.WriteAsync(new byte[] { 1 }, connectDeadline.Token);
            compare!(ComparisonCode(pin));
        }
        else await stream.WriteAsync(password?.SessionProof() ?? Invitation.SessionToken(code), connectDeadline.Token);
        waitingForConsent();
        byte[] accepted = new byte[1];
        using var approvalDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (requested is not null) approvalDeadline.CancelAfter(TimeSpan.FromSeconds(95));
        await stream.ReadExactlyAsync(accepted, approvalDeadline.Token);
        bool control = accepted[0] == SessionAcceptedWithControl && input is not null &&
            stream.NegotiatedApplicationProtocol == SessionTransport.ControlProtocol;
        if (!control && accepted[0] is not (1 or SessionAcceptedWithIdentity))
            throw new IOException("De host heeft geen toestemming gegeven.");

        Guid remoteId = Guid.Empty;
        if (control || accepted[0] == SessionAcceptedWithIdentity)
        {
            byte[] identity = new byte[16];
            await stream.ReadExactlyAsync(identity, cancellationToken);
            remoteId = new Guid(identity);
            if (remoteId == Guid.Empty)
                throw new IOException("De host stuurde een ongeldige apparaat-ID.");
        }

        if (requested is not null && (remoteId == Guid.Empty || DeviceIdentity.DisplayNumber(remoteId) != requested.Number ||
            (requested.ExpectedId is Guid saved && saved != remoteId)))
            throw new IOException("De delende computer komt niet overeen met het gekozen apparaat.");
        password?.VerifyPeer(remoteId);
        acceptedIdentity(remoteId, control);
        if (control)
            await RunDuplexAsync(ReceiveFramesAsync, ct => DesktopInput.SendAsync(stream, input!, ct), cancellationToken);
        else
            await ReceiveFramesAsync(cancellationToken);

        async Task ReceiveFramesAsync(CancellationToken ct)
        {
            byte[] length = new byte[sizeof(int)];
            while (true)
                receiveFrame(await ReadFrameAsync(stream, length, ct));
        }
    }

    private static string ComparisonCode(byte[] peerFingerprint) =>
        string.Join(" ", Convert.ToHexString(peerFingerprint.AsSpan(0, 12)).Chunk(4).Select(group => new string(group)));

    private static async Task RunDuplexAsync(Func<CancellationToken, Task> receive, Func<CancellationToken, Task> send,
        CancellationToken token)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task first = receive(session.Token), second = send(session.Token);
        Task ended = await Task.WhenAny(first, second);
        try { await ended; }
        finally
        {
            session.Cancel();
            try { await Task.WhenAll(first, second); }
            catch when (first.IsFaulted || second.IsFaulted || session.IsCancellationRequested)
            {
                // The first completion carries the session outcome. Observe the sibling during shutdown.
            }
        }
    }

    internal static async Task<byte[]> ReadFrameAsync(Stream stream, byte[] length, CancellationToken token)
    {
        // A peer closing between frames gives no reason. A partial header or payload is a broken frame.
        int count = await stream.ReadAsync(length.AsMemory(), token);
        if (count == 0)
            throw new EndOfStreamException("De schermdeling is beëindigd of de verbinding is weggevallen.");
        try
        {
            await stream.ReadExactlyAsync(length.AsMemory(count), token);
            int size = BinaryPrimitives.ReadInt32BigEndian(length);
            if (size is <= 0 or > MaxFrameBytes)
                throw new IOException("Ongeldige grootte van het schermbeeld.");

            byte[] frame = new byte[size];
            await stream.ReadExactlyAsync(frame, token);
            return frame;
        }
        catch (EndOfStreamException error)
        {
            throw new EndOfStreamException("De verbinding viel weg tijdens het ontvangen van een schermbeeld.", error);
        }
    }

    private static async Task<Stream> AcceptConnectionAsync(InternetRelay relay, string code, Action registered,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        return await relay.OfferByCodeAsync(code, registered, deadline.Token);
    }
}
