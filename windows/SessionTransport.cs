using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AngryDesk;

// The caller supplies the expected peer certificate fingerprint through a trusted channel.
internal static class SessionTransport
{
    internal static readonly SslApplicationProtocol ControlProtocol = new("angrydesk-input/1");

    internal static byte[] Fingerprint(X509Certificate certificate) =>
        certificate.GetCertHash(HashAlgorithmName.SHA256);

    public static async Task<SslStream> OpenClientAsync(Stream connection, byte[] expectedFingerprint,
        CancellationToken cancellationToken,
        SslProtocols protocols = SslProtocols.Tls13 | SslProtocols.Tls12, bool offerControl = false)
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
                ApplicationProtocols = offerControl ? [ControlProtocol] : null,
                EnabledSslProtocols = protocols,
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate is not null && CryptographicOperations.FixedTimeEquals(
                        Fingerprint(certificate), pin)
            }, cancellationToken);
            ValidateCipher(secure);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync();
            throw;
        }
    }

    public static async Task<SslStream> OpenHostAsync(Stream connection, X509Certificate2 certificate,
        CancellationToken cancellationToken,
        SslProtocols protocols = SslProtocols.Tls13 | SslProtocols.Tls12, bool offerControl = false)
    {
        var secure = new SslStream(connection);
        try
        {
            await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ApplicationProtocols = offerControl ? [ControlProtocol] : null,
                EnabledSslProtocols = protocols
            }, cancellationToken);
            ValidateCipher(secure);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync();
            throw;
        }
    }
    private static void ValidateCipher(SslStream stream)
    {
        if (stream.SslProtocol == SslProtocols.Tls13)
            return;
        if (stream.SslProtocol == SslProtocols.Tls12 && stream.NegotiatedCipherSuite is
            TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256 or
            TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384)
            return;

        throw new AuthenticationException("Windows biedt geen ondersteunde versleuteling voor deze schermsessie.");
    }
}
