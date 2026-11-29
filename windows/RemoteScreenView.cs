using System.Threading.Channels;

namespace AngryDesk;

internal sealed class RemoteScreenView : PictureBox
{
    private readonly System.Windows.Forms.Timer motion = new() { Interval = 30 };
    private DesktopInput? pendingMove;
    private ChannelWriter<DesktopInput>? writer;
    private Action? overloaded;

    internal RemoteScreenView()
    {
        Dock = DockStyle.Fill;
        SizeMode = PictureBoxSizeMode.Zoom;
        SetStyle(ControlStyles.Selectable, true);
        motion.Tick += (_, _) =>
        {
            if (pendingMove is DesktopInput move) Queue(move);
            pendingMove = null;
        };
    }

    internal void DisplayFrame(byte[] frame)
    {
        using var bytes = new MemoryStream(frame, writable: false);
        using var decoded = System.Drawing.Image.FromStream(bytes, useEmbeddedColorManagement: false, validateImageData: true);
        var previous = Image;
        Image = new Bitmap(decoded);
        previous?.Dispose();
    }

    internal void EnableInput(ChannelWriter<DesktopInput> target, Action onOverflow)
    {
        writer = target;
        overloaded = onOverflow;
        TabStop = true;
        motion.Start();
        Focus();
    }

    internal void ShowRemoteDesktop()
    {
        if (writer is null) return;
        Queue(new DesktopInput(InputAction.ReleaseAll));
        Queue(new DesktopInput(InputAction.KeyDown, Value: (short)Keys.LWin));
        Queue(new DesktopInput(InputAction.KeyDown, Value: (short)Keys.D));
        Queue(new DesktopInput(InputAction.KeyUp, Value: (short)Keys.D));
        Queue(new DesktopInput(InputAction.KeyUp, Value: (short)Keys.LWin));
    }

    internal void DisableInput()
    {
        writer = null;
        overloaded = null;
        pendingMove = null;
        motion.Stop();
        Capture = false;
        TabStop = false;
    }

    private void Queue(DesktopInput input)
    {
        if (writer?.TryWrite(input) == false) overloaded?.Invoke();
    }

    internal static Point? NormalizePoint(Size viewport, Size image, Point point, bool clamp)
    {
        if (image.Width <= 0 || image.Height <= 0 || viewport.Width <= 0 || viewport.Height <= 0) return null;
        float zoom = Math.Min((float)viewport.Width / image.Width, (float)viewport.Height / image.Height);
        int w = Math.Max(1, (int)(image.Width * zoom)), h = Math.Max(1, (int)(image.Height * zoom));
        var rect = new Rectangle((viewport.Width - w) / 2, (viewport.Height - h) / 2, w, h);
        if (!clamp && !rect.Contains(point)) return null;
        int x = Math.Clamp(point.X - rect.Left, 0, w - 1), y = Math.Clamp(point.Y - rect.Top, 0, h - 1);
        return new Point((int)Math.Round(x * 65535d / Math.Max(1, w - 1)),
            (int)Math.Round(y * 65535d / Math.Max(1, h - 1)));
    }

    private DesktopInput? At(MouseEventArgs e, InputAction action, short value, bool clamp = false)
    {
        if (writer is null || Image is null) return null;
        Point? p = NormalizePoint(ClientSize, Image.Size, e.Location, clamp);
        return p is Point pos ? new DesktopInput(action, (ushort)pos.X, (ushort)pos.Y, value) : null;
    }

    private static short ButtonCode(MouseButtons button) => button switch
    {
        MouseButtons.Left => 1, MouseButtons.Right => 2, MouseButtons.Middle => 3, _ => 0
    };

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        short button = ButtonCode(e.Button);
        if (button != 0 && At(e, InputAction.Press, button) is DesktopInput input)
        {
            Focus();
            pendingMove = null;
            Queue(input);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        pendingMove = At(e, InputAction.Move, 0, Capture);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        short button = ButtonCode(e.Button);
        if (button != 0 && At(e, InputAction.Release, button, true) is DesktopInput input)
        {
            pendingMove = null;
            Queue(input);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (At(e, InputAction.Wheel, (short)Math.Clamp(e.Delta, short.MinValue, short.MaxValue)) is DesktopInput input)
            Queue(input);
    }

    protected override bool IsInputKey(Keys keyData) => writer is not null || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (writer is null) return;
        Queue(new DesktopInput(InputAction.KeyDown, Value: (short)e.KeyCode));
        e.SuppressKeyPress = true;
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (writer is null) return;
        Queue(new DesktopInput(InputAction.KeyUp, Value: (short)e.KeyCode));
        e.Handled = true;
    }
    protected override void OnLostFocus(EventArgs e)
    {
        pendingMove = null;
        Queue(new DesktopInput(InputAction.ReleaseAll));
        base.OnLostFocus(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) motion.Dispose();
        base.Dispose(disposing);
    }
}
