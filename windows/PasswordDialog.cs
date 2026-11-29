namespace AngryDesk;

internal static class PasswordDialog
{
    internal static PasswordProfile? Ask(IWin32Window owner, string number, bool setup, Guid? expected = null, SessionAccess? currentAccess = null)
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
        using var rights = new AccessChoices(currentAccess);
        if (setup)
        {
            Label("Wachtwoord herhalen");
            panel.Controls.Add(repeat);
            Label("Wat mag de helper doen?");
            panel.Controls.Add(rights);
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
            else if (setup && rights.Selection is null) error.Text = "Kies of de helper mag meekijken of bedienen.";
            else dialog.DialogResult = DialogResult.OK;
        };
        try
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
            return new PasswordProfile(PasswordKey.Derive(number, password.Text, expected),
                rights.Selection ?? SessionAccess.View);
        }
        finally { password.Clear(); repeat.Clear(); repeat.Dispose(); }
    }

    internal static SessionAccess? ChooseAccess(IWin32Window owner, SessionAccess current)
    {
        using var dialog = new Form
        {
            Text = "AngryDesk – Toegangsrechten", StartPosition = FormStartPosition.CenterParent,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, Padding = new Padding(16) };
        var choices = new AccessChoices(current);
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(365, 0),
            Text = "Kies wat de helper met het bestaande wachtwoord mag doen. Als je de rechten wijzigt, eindigt de huidige sessie en kan de helper opnieuw verbinden." });
        panel.Controls.Add(choices);
        var buttons = new FlowLayoutPanel { AutoSize = true };
        var save = new Button { Text = "Rechten opslaan", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Annuleren", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([save, cancel]);
        panel.Controls.Add(buttons);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(owner) == DialogResult.OK ? choices.Selection : null;
    }

    private sealed class AccessChoices : FlowLayoutPanel
    {
        private readonly RadioButton view = new() { Text = "Alleen meekijken", AutoSize = true };
        private readonly RadioButton control = new() { Text = "Muis en toetsenbord toestaan", AutoSize = true };
        internal SessionAccess? Selection => control.Checked ? SessionAccess.Control : view.Checked ? SessionAccess.View : null;
        internal AccessChoices(SessionAccess? initial)
        {
            AutoSize = true;
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            Controls.AddRange([view, control]);
            view.Checked = initial == SessionAccess.View;
            control.Checked = initial == SessionAccess.Control;
        }
    }
}
