using System.Buffers.Binary;
using System.Threading.Channels;

namespace AngryDesk;

internal enum InputAction : byte { Move = 1, Press, Release, Wheel, KeyDown, KeyUp, ReleaseAll }

// Pointer coordinates are normalized against the displayed image, excluding letterboxing.
internal readonly record struct DesktopInput(InputAction Action, ushort X = 0, ushort Y = 0, short Value = 0)
{
    private const int PacketSize = 7;

    internal static async Task ReceiveAsync(Stream stream, Action<DesktopInput> apply, CancellationToken token)
    {
        byte[] data = new byte[PacketSize];
        while (true)
        {
            await stream.ReadExactlyAsync(data, token);
            var input = new DesktopInput((InputAction)data[0], BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1)),
                BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(3)), BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(5)));
            bool valid = input.Action switch
            {
                InputAction.Move or InputAction.ReleaseAll => input.Value == 0,
                InputAction.Press or InputAction.Release => input.Value is >= 1 and <= 3,
                InputAction.Wheel => input.Value != 0,
                InputAction.KeyDown or InputAction.KeyUp => input.Value is >= 8 and <= 254,
                _ => false
            };
            if (!valid) throw new IOException("Ongeldige invoer voor deze sessie.");
            token.ThrowIfCancellationRequested();
            apply(input);
        }
    }

    internal static async Task SendAsync(Stream stream, ChannelReader<DesktopInput> inputs, CancellationToken token)
    {
        byte[] data = new byte[PacketSize];
        await foreach (DesktopInput input in inputs.ReadAllAsync(token))
        {
            token.ThrowIfCancellationRequested();
            data[0] = (byte)input.Action;
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1), input.X);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(3), input.Y);
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(5), input.Value);
            await stream.WriteAsync(data, token);
        }
    }
}
