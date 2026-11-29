using System.Runtime.InteropServices;

namespace AngryDesk;

// Used only while the host's interactive control grant is active.
internal sealed class WindowsDesktopInput(Func<Rectangle> selectedDisplay, Action<bool>? blockedChanged = null) : IDisposable
{
    private bool blocked;
    private readonly HashSet<short> keys = [];
    private readonly HashSet<short> buttons = [];

    internal void Apply(DesktopInput input)
    {
        if (input.Action == InputAction.ReleaseAll) { ReleaseHeld(); return; }
        if (blocked && !ReleaseHeld()) return;

        if (input.Action is InputAction.KeyDown or InputAction.KeyUp)
        {
            bool up = input.Action == InputAction.KeyUp;
            if (up && !keys.Contains(input.Value)) return;
            if (!Send(Key(input.Value, up))) return;
            if (up) keys.Remove(input.Value); else keys.Add(input.Value);
            return;
        }

        Rectangle display = selectedDisplay();
        Rectangle desktop = SystemInformation.VirtualScreen;
        int x = display.Left + (int)Math.Round(input.X * (display.Width - 1) / 65535d);
        int y = display.Top + (int)Math.Round(input.Y * (display.Height - 1) / 65535d);
        int dx = (int)Math.Round((x - desktop.Left) * 65535d / Math.Max(1, desktop.Width - 1));
        int dy = (int)Math.Round((y - desktop.Top) * 65535d / Math.Max(1, desktop.Height - 1));
        const uint absoluteMove = 0x8000 | 0x4000 | 0x0001;
        uint flags = absoluteMove;
        if (input.Action == InputAction.Wheel) flags |= 0x0800;
        if (input.Action is InputAction.Press or InputAction.Release)
        {
            if (input.Action == InputAction.Release && !buttons.Contains(input.Value)) return;
            flags |= ButtonFlag(input.Value, input.Action == InputAction.Release);
        }
        if (!Send(Mouse(flags, dx, dy, input.Action == InputAction.Wheel ? input.Value : 0))) return;
        if (input.Action == InputAction.Press) buttons.Add(input.Value);
        if (input.Action == InputAction.Release) buttons.Remove(input.Value);
    }

    private bool ReleaseHeld()
    {
        // Retain blocked releases and retry on the next input on this desktop.
        keys.RemoveWhere(key => TrySend(Key(key, true)));
        buttons.RemoveWhere(button => TrySend(Mouse(ButtonFlag(button, true))));
        bool released = keys.Count == 0 && buttons.Count == 0;
        if (!released) SetBlocked(true);
        return released;
    }

    public void Dispose() => ReleaseHeld();

    private static uint ButtonFlag(short button, bool up) => button switch
    {
        1 => up ? 0x0004u : 0x0002u,
        2 => up ? 0x0010u : 0x0008u,
        3 => up ? 0x0040u : 0x0020u,
        _ => throw new ArgumentOutOfRangeException(nameof(button))
    };

    private static NativeInput Mouse(uint flags, int x = 0, int y = 0, int data = 0) =>
        new() { Payload = new() { Mouse = new() { X = x, Y = y, Data = data, Flags = flags } } };

    private static NativeInput Key(short key, bool up)
    {
        bool extended = key is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or 0x5C or 0x6F or 0xA3 or 0xA5;
        return new NativeInput { Type = 1, Payload = new() { Key = new() {
            VirtualKey = (ushort)key, Flags = (up ? 2u : 0u) | (extended ? 1u : 0u)
        } } };
    }

    private static bool TrySend(NativeInput input) => SendInput(1, ref input, Marshal.SizeOf<NativeInput>()) == 1;
    private bool Send(NativeInput input)
    {
        bool sent = TrySend(input);
        SetBlocked(!sent);
        return sent;
    }

    private void SetBlocked(bool value)
    {
        if (value == blocked) return;
        blocked = value;
        blockedChanged?.Invoke(value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInput { public uint Type; public Payload Payload; }
    [StructLayout(LayoutKind.Explicit)]
    private struct Payload
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y, Data; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, ref NativeInput input, int size);
}
