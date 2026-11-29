namespace AngryDesk;

internal static class PasswordDialog
{
    internal static PasswordProfile? Ask(IWin32Window owner, string number, bool setup, Guid? expected = null)
        => AskCore(owner, number, setup, expected, out _);

    internal static PasswordProfile? AskToConnect(IWin32Window owner, string number, Guid? expected, out bool request)
        => AskCore(owner, number, false, expected, out request);

    private static PasswordProfile? AskCore(IWin32Window owner, string number, bool setup, Guid? expected, out bool request)
    {
        request = false;
        using var dialog = new Form
        {
            Text = setup ? "AngryDesk – Wachtwoord instellen" : "AngryDesk – Verbinden",
            StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false
        };
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16), Dock = DockStyle.Fill };
        void Label(string value) => panel.Controls.Add(new Label { Text = value, AutoSize = true, MaximumSize = new Size(390, 0) });
        Label(setup ? $"Toegang tot deze pc · {number}" : $"Verbinden met pc {number}");
        if (!setup) Label("Vul het wachtwoord van Cliënt in of stuur de eigenaar een verbindingsverzoek.");
        if (setup) Label("Met dit wachtwoord kan de helper je scherm zien en je muis en toetsenbord bedienen zolang Cliënt open en beschikbaar is. Kies minstens 12 tekens.");
        var password = new TextBox { UseSystemPasswordChar = true, MaxLength = 256, Width = 350,
            AccessibleName = "Wachtwoord" };
        panel.Controls.Add(password);
        var repeat = new TextBox { UseSystemPasswordChar = true, MaxLength = 256, Width = 350, AccessibleName = "Wachtwoord herhalen" };
        if (setup)
        {
            Label("Wachtwoord herhalen");
            panel.Controls.Add(repeat);
        }
        var error = new Label { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(390, 0) };
        panel.Controls.Add(error);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var ok = new Button { Text = setup ? "Opslaan en bediening toestaan" : "Verbinden", AutoSize = true };
        var cancel = new Button { Text = "Annuleren", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok);
        if (!setup) buttons.Controls.Add(new Button { Text = "Verzoek sturen", AutoSize = true, DialogResult = DialogResult.Retry });
        buttons.Controls.Add(cancel);
        panel.Controls.Add(buttons);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(password.Text) || (setup && password.Text.Length < 12))
                error.Text = setup ? "Gebruik minstens 12 tekens." : "Vul het wachtwoord van deze pc in.";
            else if (setup && password.Text != repeat.Text) error.Text = "De wachtwoorden komen niet overeen.";
            else dialog.DialogResult = DialogResult.OK;
        };
        try
        {
            var result = dialog.ShowDialog(owner);
            request = !setup && result == DialogResult.Retry;
            if (result != DialogResult.OK) return null;
            return new PasswordProfile(PasswordKey.Derive(number, password.Text, expected),
                setup ? SessionAccess.Control : SessionAccess.View);
        }
        finally { password.Clear(); repeat.Clear(); repeat.Dispose(); }
    }
}
