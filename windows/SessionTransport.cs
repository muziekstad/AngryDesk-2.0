using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

// The caller supplies the expected peer certificate fingerprint through a trusted channel.
internal static class SessionTransport
{
    internal static byte[] Fingerprint(X509Certificate certificate) =>
        certificate.GetCertHash(HashAlgorithmName.SHA256);

    public static async Task<SslStream> OpenClientAsync(Stream connection, byte[] expectedFingerprint,
        CancellationToken cancellationToken)
    {
        if (expectedFingerprint.Length != SHA256.HashSizeInBytes)
            throw new ArgumentException("Verwacht een SHA-256-certificaatvingerafdruk.", nameof(expectedFingerprint));

        byte[] pin = (byte[])expectedFingerprint.Clone();
        var secure = new SslStream(connection);
        try
        {
            await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "angrydesk-peer",
                EnabledSslProtocols = SslProtocols.Tls13,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate is not null && CryptographicOperations.FixedTimeEquals(
                        Fingerprint(certificate), pin)
            }, cancellationToken);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync();
            throw;
        }
    }

    public static async Task<SslStream> OpenHostAsync(Stream connection, X509Certificate2 certificate,
        CancellationToken cancellationToken)
    {
        var secure = new SslStream(connection);
        try
        {
            await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.Tls13
            }, cancellationToken);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync();
            throw;
        }
    }
}
