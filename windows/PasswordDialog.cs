namespace AngryDesk;

internal static class PasswordDialog
{
    internal static PasswordProfile? Ask(IWin32Window owner, string number, bool setup, Guid? expected = null)
    {
        using var dialog = new Form
        {
            Text = setup ? "AngryDesk – Wachtwoord instellen" : "AngryDesk – Verbinden",
            StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false
        };
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16), Dock = DockStyle.Fill };
        void Label(string value) => panel.Controls.Add(new Label { Text = value, AutoSize = true, MaximumSize = new Size(390, 0) });
        Label(setup ? $"Toegang tot deze pc · {number}" : $"Wachtwoord voor pc {number}");
        if (setup) Label("Wie dit wachtwoord kent kan verbinden zolang Cliënt open en beschikbaar is. Kies minstens 12 tekens.");
        var password = new TextBox { UseSystemPasswordChar = true, MaxLength = 256, Width = 350,
            AccessibleName = "Wachtwoord" };
        panel.Controls.Add(password);
        var repeat = new TextBox { UseSystemPasswordChar = true, MaxLength = 256, Width = 350, AccessibleName = "Wachtwoord herhalen" };
        var control = new CheckBox { Text = "Muis en toetsenbord toestaan", AutoSize = true };
        if (setup)
        {
            Label("Wachtwoord herhalen");
            panel.Controls.Add(repeat);
            panel.Controls.Add(control);
        }
        var error = new Label { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(390, 0) };
        panel.Controls.Add(error);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var ok = new Button { Text = setup ? "Opslaan en beschikbaar maken" : "Verbinden", AutoSize = true };
        var cancel = new Button { Text = "Annuleren", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.AddRange([ok, cancel]);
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
            if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
            return new PasswordProfile(PasswordKey.Derive(number, password.Text, expected),
                setup && control.Checked ? SessionAccess.Control : SessionAccess.View);
        }
        finally { password.Clear(); repeat.Clear(); repeat.Dispose(); control.Dispose(); }
    }
}
