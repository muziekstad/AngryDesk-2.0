using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

internal static class SessionTransportTest
{
    public static async Task<bool> RunAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=angrydesk-peer", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(15));
        // Schannel needs access to the private key through the Windows key store.
        byte[] pfx = generated.Export(X509ContentType.Pfx);
        using var certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(pfx);
        byte[] pin = SessionTransport.Fingerprint(certificate);
        if (!await CheckAsync(certificate, pin, SslProtocols.Tls13, expectSuccess: true, cancellation.Token) ||
            !await CheckAsync(certificate, pin, SslProtocols.Tls12, expectSuccess: true, cancellation.Token))
            return false;

        pin[0] ^= 1;
        return await CheckAsync(certificate, pin, SslProtocols.Tls13, expectSuccess: false, cancellation.Token) &&
            await CheckAsync(certificate, pin, SslProtocols.Tls12, expectSuccess: false, cancellation.Token);
    }

    private static async Task<bool> CheckAsync(X509Certificate2 certificate, byte[] pin, SslProtocols protocol, bool expectSuccess,
        CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, cancellationToken);
        using TcpClient server = await listener.AcceptTcpClientAsync(cancellationToken);

        Task<System.Net.Security.SslStream> host = SessionTransport.OpenHostAsync(
            server.GetStream(), certificate, cancellationToken, protocol);
        System.Net.Security.SslStream viewer;
        try
        {
            viewer = await SessionTransport.OpenClientAsync(client.GetStream(), pin, cancellationToken);
        }
        catch (AuthenticationException) when (!expectSuccess)
        {
            client.Close();
            try
            {
                await using var rejectedPeer = await host;
            }
            catch (Exception error) when (error is AuthenticationException or IOException) { }
            return true;
        }

        await using var authenticatedViewer = viewer;
        await using var peer = await host;
        if (!expectSuccess || viewer.SslProtocol != protocol)
            return false;

        byte[] message = "AngryDesk"u8.ToArray();
        byte[] received = new byte[message.Length];
        await viewer.WriteAsync(message, cancellationToken);
        await peer.ReadExactlyAsync(received, cancellationToken);
        return message.AsSpan().SequenceEqual(received);
    }
}
