using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Agreement.JPake;
using Org.BouncyCastle.Math;

namespace AngryDesk;

internal static class Invitation
{
    private const int LocatorLength = 4;
    private const int CodeLength = 8;
    private const int MaxIntegerBytes = 385;

    public static string CreateCode() => RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);

    public static bool IsCode(string code) => code.Length == CodeLength && code.All(char.IsAsciiDigit);
    public static byte[] Locator(string code) => Encoding.ASCII.GetBytes("AngryDesk invitation v2:" + code[..LocatorLength]);
    public static byte[] SessionToken(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    internal static Task<byte[]> AuthenticateAsync(Stream stream, string code, byte[]? hostPin, CancellationToken token) =>
        AuthenticateSecretAsync(stream, code[LocatorLength..].ToCharArray(), hostPin, token);

    internal static async Task<byte[]> AuthenticateSecretAsync(Stream stream, char[] password, byte[]? hostPin, CancellationToken token)
    {
        try { return await ExchangeAsync(stream, password, hostPin, token); }
        finally { Array.Clear(password); }
    }

    private static async Task<byte[]> ExchangeAsync(Stream stream, char[] password, byte[]? hostPin, CancellationToken token)
    {
        bool isHost = hostPin is not null;
        string local = isHost ? "host" : "viewer";
        string remote = isHost ? "viewer" : "host";
        var participant = new JPakeParticipant(local, password);

        var one = participant.CreateRound1PayloadToSend();
        await SendAsync(stream, [one.Gx1, one.Gx2, .. one.KnowledgeProofForX1, .. one.KnowledgeProofForX2], token);
        var first = await ReceiveAsync(stream, 6, token);
        participant.ValidateRound1PayloadReceived(new JPakeRound1Payload(remote, first[0], first[1], first[2..4], first[4..6]));

        var two = participant.CreateRound2PayloadToSend();
        await SendAsync(stream, [two.A, .. two.KnowledgeProofForX2s], token);
        var second = await ReceiveAsync(stream, 3, token);
        participant.ValidateRound2PayloadReceived(new JPakeRound2Payload(remote, second[0], second[1..3]));

        var secret = participant.CalculateKeyingMaterial();
        var three = participant.CreateRound3PayloadToSend(secret);
        await SendAsync(stream, [three.MacTag], token);
        var third = await ReceiveAsync(stream, 1, token);
        participant.ValidateRound3PayloadReceived(new JPakeRound3Payload(remote, third[0]), secret);

        byte[] material = secret.ToByteArrayUnsigned();
        byte[] key = HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 32,
            info: "AngryDesk invitation v2 certificate"u8.ToArray());
        CryptographicOperations.ZeroMemory(material);
        try
        {
            byte[] proof = new byte[64];
            if (hostPin is not null)
            {
                hostPin.CopyTo(proof, 0);
                HMACSHA256.HashData(key, proof.AsSpan(0, 32), proof.AsSpan(32));
                await stream.WriteAsync(proof, token);
                return hostPin;
            }

            await stream.ReadExactlyAsync(proof, token);
            byte[] pin = proof[..32];
            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key, pin), proof.AsSpan(32)))
                throw new IOException("De internetuitnodiging kon niet veilig worden geverifieerd.");
            return pin;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static async Task SendAsync(Stream stream, BigInteger[] values, CancellationToken token)
    {
        using var frame = new MemoryStream();
        byte[] size = new byte[2];
        foreach (BigInteger value in values)
        {
            byte[] bytes = value.ToByteArray();
            BinaryPrimitives.WriteUInt16BigEndian(size, checked((ushort)bytes.Length));
            frame.Write(size);
            frame.Write(bytes);
        }
        await stream.WriteAsync(frame.ToArray(), token);
    }

    private static async Task<BigInteger[]> ReceiveAsync(Stream stream, int count, CancellationToken token)
    {
        var values = new BigInteger[count];
        byte[] size = new byte[2];
        for (int index = 0; index < count; index++)
        {
            await stream.ReadExactlyAsync(size, token);
            int length = BinaryPrimitives.ReadUInt16BigEndian(size);
            if (length is <= 0 or > MaxIntegerBytes)
                throw new IOException("De internetuitnodiging bevat een ongeldig bericht.");
            byte[] bytes = new byte[length];
            await stream.ReadExactlyAsync(bytes, token);
            values[index] = new BigInteger(bytes);
        }
        return values;
    }
}
