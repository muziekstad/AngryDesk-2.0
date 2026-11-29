using System.Windows.Forms;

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
}
