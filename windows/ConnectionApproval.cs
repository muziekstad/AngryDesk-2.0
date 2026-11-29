namespace AngryDesk;

internal static class ConnectionApproval
{
    internal static async Task<bool> AskAsync(Form owner, string comparison, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var dialog = new Form { Text = "AngryDesk – Verbindingsverzoek", StartPosition = FormStartPosition.CenterScreen,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, TopMost = true,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(16) };
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(400, 0), Text =
            "Een helper wil deze pc bedienen. Vergelijk deze controlecode met de code in Hoofd, bijvoorbeeld telefonisch. Sta alleen toe als de codes overeenkomen en je deze helper verwacht." });
        panel.Controls.Add(new TextBox { Text = comparison, ReadOnly = true, Width = 350, AccessibleName = "Controlecode" });
        var buttons = new FlowLayoutPanel { AutoSize = true };
        var allow = new Button { Text = "Verbinding toestaan", AutoSize = true };
        var deny = new Button { Text = "Weigeren", AutoSize = true };
        bool allowed = false;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        allow.Click += (_, _) => { allowed = true; dialog.Close(); };
        deny.Click += (_, _) => dialog.Close();
        buttons.Controls.AddRange([deny, allow]);
        panel.Controls.Add(buttons);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = deny;
        dialog.CancelButton = deny;
        dialog.FormClosed += (_, _) => closed.TrySetResult();
        if (owner.WindowState == FormWindowState.Minimized) owner.WindowState = FormWindowState.Normal;
        dialog.Show(owner);
        var ui = SynchronizationContext.Current!;
        using var cancel = token.Register(() => ui.Post(_ => { if (!dialog.IsDisposed) dialog.Close(); }, null));
        await closed.Task;
        return allowed && !token.IsCancellationRequested;
    }
}
