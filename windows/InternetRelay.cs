using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;

namespace AngryDesk;

internal sealed class InternetRelay
{
    internal static InternetRelay Default { get; } = new(
        new Uri("wss://angrydesk-internet-relay-production.up.railway.app/tunnel"), null);

    private readonly Uri endpoint;
    private readonly HttpMessageInvoker? http;

    private InternetRelay(Uri endpoint, HttpMessageInvoker? http)
    {
        this.endpoint = endpoint;
        this.http = http;
    }

    internal static InternetRelay ForLoopback(Uri endpoint, HttpMessageInvoker http)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != "wss" || endpoint.Host != "127.0.0.1" ||
            endpoint.AbsolutePath != "/tunnel" || endpoint.UserInfo != "" || endpoint.Query != "" ||
            endpoint.Fragment != "")
            throw new ArgumentException("Verwacht een lokaal WSS-tunneladres.", nameof(endpoint));
        return new InternetRelay(endpoint, http);
    }

    internal Task<Stream> OfferByCodeAsync(string code, Action ready, CancellationToken cancellationToken) =>
        PairAsync(3, Invitation.Locator(code), ready, cancellationToken);

    internal Task<Stream> JoinByCodeAsync(string code, CancellationToken cancellationToken) =>
        PairAsync(4, Invitation.Locator(code), null, cancellationToken);

    internal Task<Stream> OfferDeviceAsync(PasswordKey key, Action ready, CancellationToken token) =>
        PairAsync(3, key.Locator(), ready, token);

    internal Task<Stream> JoinDeviceAsync(PasswordKey key, CancellationToken token) =>
        PairAsync(4, key.Locator(), null, token);

    private static byte[] RequestLocator(string number) => PasswordKey.IsNumber(number)
        ? System.Text.Encoding.ASCII.GetBytes("AngryDesk attended request v1/" + number)
        : throw new ArgumentException("Ongeldig pc-nummer.");

    internal Task<Stream> OfferRequestAsync(string number, Action ready, CancellationToken token) =>
        PairAsync(3, RequestLocator(number), ready, token);
    internal Task<Stream> JoinRequestAsync(string number, CancellationToken token) =>
        PairAsync(4, RequestLocator(number), null, token);

    private async Task<Stream> PairAsync(byte command, byte[] token, Action? registered,
        CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        try
        {
            await socket.ConnectAsync(endpoint, http, cancellationToken);
            var stream = new RelayStream(socket);
            byte[] request = new byte[33];
            request[0] = command;
            SHA256.HashData(token, request.AsSpan(1));
            await stream.WriteAsync(request, cancellationToken);
            byte[] status = new byte[1];
            if (registered is not null)
            {
                await stream.ReadExactlyAsync(status, cancellationToken);
                if (status[0] != 2)
                    throw new IOException("De relay kon de uitnodiging niet registreren.");
                registered();
            }
            await stream.ReadExactlyAsync(status, cancellationToken);
            if (status[0] != 1)
                throw new IOException("De uitnodiging is verlopen of de andere computer is niet bereikbaar.");
            return stream;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private sealed class RelayStream(ClientWebSocket socket) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) =>
            WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty)
                return 0;
            while (true)
            {
                ValueWebSocketReceiveResult received = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (received.MessageType == WebSocketMessageType.Close)
                    return 0;
                if (received.MessageType != WebSocketMessageType.Binary)
                    throw new IOException("De relay stuurde een ongeldig bericht.");
                if (received.Count != 0)
                    return received.Count;
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            buffer.IsEmpty ? ValueTask.CompletedTask
                : socket.SendAsync(buffer, WebSocketMessageType.Binary, true, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                socket.Dispose();
            base.Dispose(disposing);
        }
    }
}
