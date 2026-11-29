using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;

namespace AngryDesk;

internal static class InvitationTest
{
    public static async Task<bool> RunAsync()
    {
        string code = Invitation.CreateCode();
        if (code.Length != 8 || !Invitation.IsCode(code) || Invitation.IsCode("1234567890123456"))
            return false;
        string wrongCode = code[..^1] + (code[^1] == '0' ? '1' : '0');
        if (!Invitation.Locator(code).AsSpan().SequenceEqual(Invitation.Locator(wrongCode)))
            return false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        return await RunPairAsync(code, code, timeout.Token) &&
            await RunPairAsync(code, wrongCode, timeout.Token);
    }

    private static async Task<bool> RunPairAsync(string hostCode, string viewerCode, CancellationToken token)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var viewer = new TcpClient();
        await viewer.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
        using TcpClient host = await listener.AcceptTcpClientAsync(token);
        byte[] pin = RandomNumberGenerator.GetBytes(32);
        Task<byte[]> hostTask = Invitation.AuthenticateAsync(host.GetStream(), hostCode, pin, token);
        Task<byte[]> viewerTask = Invitation.AuthenticateAsync(viewer.GetStream(), viewerCode, null, token);
        try
        {
            await Task.WhenAll(hostTask, viewerTask);
            return hostCode == viewerCode && viewerTask.Result.AsSpan().SequenceEqual(pin);
        }
        catch (CryptoException) when (hostCode != viewerCode)
        {
            return hostTask.Exception?.GetBaseException() is CryptoException &&
                viewerTask.Exception?.GetBaseException() is CryptoException;
        }
    }
}
