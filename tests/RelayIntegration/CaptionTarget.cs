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
            using var target = new Form { Text = "AngryDesk isolated caption target",
                TopMost = true, WindowState = FormWindowState.Maximized };
            Application.Run(target);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    internal static async Task MinimizeAsync(RemoteScreenView view, Func<Point, Point> inViewer,
        Rectangle desktop, CancellationToken token)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(typeof(CaptionTarget).Assembly.Location);
        start.ArgumentList.Add("--caption-target");
        using var target = Process.Start(start) ?? throw new Exception("The isolated caption target did not launch.");
        try
        {
            nint hwnd;
            do
            {
                await Task.Delay(60, token);
                target.Refresh();
                hwnd = target.MainWindowHandle;
            } while (hwnd == 0 || !IsZoomed(hwnd));

            int y = Screen.FromRectangle(desktop).WorkingArea.Top + SystemInformation.CaptionHeight / 2;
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
                if (IsIconic(hwnd)) return;
                await Task.Delay(60, token);
            }
            nint at = WindowFromPoint(minus);
            var title = new System.Text.StringBuilder(160);
            GetWindowText(at, title, title.Capacity);
            throw new Exception($"Windows did not minimize the target: target={hwnd}, point={minus}, pointer={Cursor.Position}, hit={at} ({title}).");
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
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int size);
}
