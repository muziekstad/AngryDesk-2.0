namespace AngryDesk;

internal sealed partial class ScreenSessionWindow
{
    private readonly FlowLayoutPanel viewerToolbar = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
        Visible = false, BackColor = Color.FromArgb(38, 38, 40), Padding = new Padding(2),
        AccessibleName = "AngryDesk-sessiebalk"
    };
    private readonly Button changeView = new() { Text = "Venster (F11)", AutoSize = true, TabStop = false };
    private readonly System.Windows.Forms.Timer autoHide = new() { Interval = 2500 };
    private Control connectionFields = null!;
    private bool viewerActive;
    private Rectangle? windowedBounds;
    private FormWindowState windowedState;
    private FormBorderStyle windowedBorder;

    private void SetUpViewerToolbar(Control fields)
    {
        connectionFields = fields;
        screen.BackColor = Color.Black;
        KeyPreview = true;
        var desktop = new Button { Text = "Bureaublad tonen", AutoSize = true, TabStop = false };
        desktop.Click += (_, _) => { screen.ShowRemoteDesktop(); screen.Focus(); };
        var minimize = new Button { Text = "Hoofd minimaliseren", AutoSize = true, TabStop = false };
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        var end = new Button { Text = "Sessie stoppen", AutoSize = true, TabStop = false };
        end.Click += (_, _) => session?.Cancel();
        changeView.Click += (_, _) => ToggleViewerMode();
        viewerToolbar.Controls.AddRange([desktop, changeView, minimize, end]);
        sessionPanel.Controls.Add(viewerToolbar);
        viewerToolbar.BringToFront();
        sessionPanel.SizeChanged += (_, _) => PositionToolbar();
        viewerToolbar.SizeChanged += (_, _) => PositionToolbar();
        screen.MouseMove += (_, e) =>
        {
            if (viewerActive && e.Button == MouseButtons.None && e.Y < LogicalToDeviceUnits(6) &&
                Math.Abs(e.X - screen.Width / 2) <= viewerToolbar.Width / 2) ShowViewerToolbar();
        };
        autoHide.Tick += (_, _) =>
        {
            if (viewerToolbar.RectangleToScreen(viewerToolbar.ClientRectangle).Contains(Cursor.Position)) return;
            autoHide.Stop();
            if (viewerToolbar.ContainsFocus) screen.Focus();
            viewerToolbar.Visible = false;
        };
        Disposed += (_, _) => autoHide.Dispose();
    }

    private void PositionToolbar() =>
        viewerToolbar.Location = new Point(Math.Max(0, (sessionPanel.ClientSize.Width - viewerToolbar.Width) / 2), 0);

    private void ShowViewerToolbar()
    {
        viewerToolbar.Visible = true;
        PositionToolbar();
        viewerToolbar.BringToFront();
        autoHide.Stop();
        autoHide.Start();
    }

    private void BeginViewerPresentation()
    {
        viewerActive = true;
        connectionFields.Visible = false;
        status.Visible = false;
        ToggleViewerMode();
    }

    private void ToggleViewerMode()
    {
        if (!viewerActive) return;
        if (windowedBounds.HasValue) RestoreViewerBounds();
        else
        {
            Rectangle monitor = Screen.FromControl(this).Bounds;
            windowedState = WindowState;
            windowedBounds = windowedState == FormWindowState.Normal ? Bounds : RestoreBounds;
            windowedBorder = FormBorderStyle;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = monitor;
        }
        changeView.Text = windowedBounds.HasValue ? "Venster (F11)" : "Volledig scherm (F11)";
        ShowViewerToolbar();
        screen.Focus();
    }

    private void RestoreViewerBounds()
    {
        if (windowedBounds is not Rectangle previous) return;
        windowedBounds = null;
        FormBorderStyle = windowedBorder;
        Bounds = previous;
        WindowState = windowedState;
    }

    private void EndViewerPresentation()
    {
        if (!viewerActive) return;
        viewerActive = false;
        autoHide.Stop();
        viewerToolbar.Visible = false;
        RestoreViewerBounds();
        connectionFields.Visible = true;
        status.Visible = true;
        Text = "AngryDesk – Schermsessie";
    }

    protected override bool ProcessKeyPreview(ref Message m)
    {
        const int keyDown = 0x0100, keyUp = 0x0101;
        if (viewerActive && (m.Msg is keyDown or keyUp) && (Keys)(int)m.WParam == Keys.F11 && ModifierKeys == Keys.None)
        {
            // Consume both halves locally. A held key must toggle the window only once.
            if (m.Msg == keyDown && (m.LParam.ToInt64() & (1L << 30)) == 0) ToggleViewerMode();
            return true;
        }
        return base.ProcessKeyPreview(ref m);
    }
}
