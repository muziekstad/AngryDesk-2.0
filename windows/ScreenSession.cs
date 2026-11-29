using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

internal static class ScreenSession
{
    internal const int MaxFrameBytes = 4 * 1024 * 1024;
    private const int TokenBytes = 32;
    private const byte SessionAcceptedWithIdentity = 2;

    internal static async Task ShareAsync(InternetRelay relay, string shortCode, Guid identity, Action registered,
        Func<Task<bool>> requestConsent, Func<byte[]> captureFrame, CancellationToken cancellationToken)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=angrydesk-peer", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(8));
        byte[] pfx = generated.Export(X509ContentType.Pfx);
        using var certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(pfx);
        byte[] token = Invitation.SessionToken(shortCode);
        byte[] pin = SessionTransport.Fingerprint(certificate);

        await using Stream connection = await AcceptConnectionAsync(relay, shortCode, registered, cancellationToken);
        using var handshakeDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        await Invitation.AuthenticateAsync(connection, shortCode, pin, handshakeDeadline.Token);
        await using var stream = await SessionTransport.OpenHostAsync(connection, certificate, handshakeDeadline.Token);
        byte[] proof = new byte[TokenBytes];
        await stream.ReadExactlyAsync(proof, handshakeDeadline.Token);
        if (!CryptographicOperations.FixedTimeEquals(proof, token))
            throw new IOException("De uitnodiging klopt niet.");

        if (!await requestConsent())
            return;

        cancellationToken.ThrowIfCancellationRequested();
        await stream.WriteAsync(new byte[] { SessionAcceptedWithIdentity }, cancellationToken);
        await stream.WriteAsync(identity.ToByteArray(), cancellationToken);
        byte[] length = new byte[sizeof(int)];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] frame = captureFrame();
            BinaryPrimitives.WriteInt32BigEndian(length, frame.Length);
            await stream.WriteAsync(length, cancellationToken);
            await stream.WriteAsync(frame, cancellationToken);
            await Task.Delay(350, cancellationToken);
        }
    }

    internal static async Task ViewAsync(InternetRelay relay, string code, Action waitingForConsent,
        Action<Guid> acceptedIdentity, Action<byte[]> receiveFrame, CancellationToken cancellationToken)
    {
        if (!Invitation.IsCode(code))
            throw new ArgumentException("Vul de 8-cijferige internetcode in.");

        using var connectDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectDeadline.CancelAfter(TimeSpan.FromSeconds(25));
        await using Stream connection = await relay.JoinByCodeAsync(code, connectDeadline.Token);
        byte[] pin = await Invitation.AuthenticateAsync(connection, code, null, connectDeadline.Token);
        await using var stream = await SessionTransport.OpenClientAsync(connection, pin, connectDeadline.Token);
        await stream.WriteAsync(Invitation.SessionToken(code), connectDeadline.Token);
        waitingForConsent();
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

        acceptedIdentity(remoteId);
        byte[] length = new byte[sizeof(int)];
        while (true)
            receiveFrame(await ReadFrameAsync(stream, length, cancellationToken));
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
