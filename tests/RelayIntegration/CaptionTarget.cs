using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AngryDesk;

internal static class CaptionTarget
{
    internal static void Run()
    {
        var thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var target = new ObservedForm { Text = "AngryDesk isolated caption target",
                TopMost = true, BackColor = Color.MediumOrchid, WindowState = FormWindowState.Maximized };
            target.Shown += (_, _) => target.BeginInvoke(() => Console.WriteLine($"READY {target.Handle}"));
            Application.Run(target);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    private sealed class ObservedForm : Form
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg is 0x0112 or 0x0005 or 0x00a1 or 0x00a2 or 0x0010)
                Console.WriteLine($"CAPTION hwnd={m.HWnd} msg={m.Msg:X} w={m.WParam:X} l={m.LParam:X}");
            base.WndProc(ref m);
        }
    }

    internal static async Task MinimizeAsync(RemoteScreenView view, Func<Point, Point> inViewer,
        Rectangle desktop, Func<Task> verifyNewFrame, CancellationToken token)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(typeof(CaptionTarget).Assembly.Location);
        start.ArgumentList.Add("--caption-target");
        using var target = Process.Start(start) ?? throw new Exception("The isolated caption target did not launch.");
        try
        {
            string? line;
            long id = 0;
            while ((line = await target.StandardOutput.ReadLineAsync(token)) is not null)
            {
                if (line.StartsWith("READY ") && long.TryParse(line[6..], out id)) break;
            }
            if (id == 0) throw new Exception("The isolated target exited before it showed its window.");
            nint hwnd = (nint)id;
            var trace = target.StandardOutput.ReadToEndAsync(token);
            int y = Screen.FromRectangle(desktop).WorkingArea.Top + SystemInformation.CaptionHeight / 2;
            // Wait until Windows has painted the test window before interacting with its caption.
            using var sample = new Bitmap(1, 1);
            var center = new Point(desktop.Left + desktop.Width / 2, desktop.Top + desktop.Height / 2);
            using var g = Graphics.FromImage(sample);
            do
            {
                await Task.Delay(80, token);
                g.CopyFromScreen(center, Point.Empty, sample.Size);
            } while (!IsZoomed(hwnd) || sample.GetPixel(0, 0).ToArgb() != Color.MediumOrchid.ToArgb());
            var hits = new List<int>();
            for (int x = desktop.Right - 2; x > Math.Max(desktop.Left, desktop.Right - 300); x -= 2)
            {
                if (SendMessage(hwnd, 0x0084, 0, Packed(new Point(x, y))) == 8) hits.Add(x); // HTMINBUTTON
            }
            if (hits.Count == 0) throw new Exception("Windows did not identify the native minimize button.");
            var minus = new Point(hits[hits.Count / 2], y);
            if (WindowFromPoint(minus) != hwnd) throw new Exception("The native minimize button is covered.");

            nint point = Packed(inViewer(minus));
            SendMessage(view.Handle, 0x0200, 0, point);
            SendMessage(view.Handle, 0x0201, 1, point);
            SendMessage(view.Handle, 0x0202, 0, point);
            for (int attempt = 0; attempt < 80; attempt++)
            {
                if (IsIconic(hwnd))
                {
                    await verifyNewFrame();
                    if (target.HasExited || !IsIconic(hwnd)) throw new Exception("The target did not remain minimized.");
                    return;
                }
                await Task.Delay(60, token);
            }
            nint at = WindowFromPoint(minus);
            var title = new System.Text.StringBuilder(160);
            GetWindowText(at, title, title.Capacity);
            string state = $"exited={target.HasExited}, stillMaximized={IsZoomed(hwnd)}, visible={IsWindowVisible(hwnd)}";
            if (!target.HasExited) target.Kill(entireProcessTree: true);
            throw new Exception($"Minimize failed: target={hwnd} {state}, expected={minus}, actual={Cursor.Position}, hit={at} ({title}). " + await trace);
        }
        finally
        {
            if (!target.HasExited)
            {
                target.CloseMainWindow();
                if (!target.WaitForExit(1200)) target.Kill(entireProcessTree: true);
            }
        }
    }

    private static nint Packed(Point point) => (point.Y << 16) | (point.X & 0xffff);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int size);
}
