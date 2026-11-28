using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AngryDesk;

internal sealed class VideoCallWindow : Form
{
    private const string Origin = "https://call.angrydesk.invalid";
    private const string StartPage = Origin + "/video.html";
    private readonly WebView2 view = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Top, AutoSize = true, Text = "Videobellen laden…" };

    public VideoCallWindow()
    {
        Text = "AngryDesk · Videobellen";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 720);
        MinimumSize = new Size(540, 450);
        Controls.Add(view);
        Controls.Add(status);
        Shown += async (_, _) => await OpenAsync();
    }

    private async Task OpenAsync()
    {
        try
        {
            string browserData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AngryDesk", "Video", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: browserData);
            if (IsDisposed)
                return;
            await view.EnsureCoreWebView2Async(environment);
            if (IsDisposed)
                return;

            CoreWebView2 browser = view.CoreWebView2;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.NavigationStarting += (_, args) => args.Cancel = args.Uri != StartPage;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            browser.PermissionRequested += (_, args) => RequestPermission(args);
            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            browser.WebResourceRequested += (_, args) => ServeLocalAsset(environment, args);
            browser.NavigationCompleted += (_, args) =>
                status.Text = args.IsSuccess ? "" : "Het videovenster kon niet worden geladen.";
            browser.Navigate(StartPage);
        }
        catch (Exception error) when (error is WebView2RuntimeNotFoundException or
            InvalidOperationException or System.Runtime.InteropServices.COMException or IOException)
        {
            if (!IsDisposed)
                status.Text = "Videobellen vereist een werkende Microsoft Edge WebView2-runtime.";
        }
    }

    private static void ServeLocalAsset(CoreWebView2Environment environment, CoreWebView2WebResourceRequestedEventArgs args)
    {
        (string? name, string? contentType) = args.Request.Uri switch
        {
            StartPage => ("AngryDesk.Video.html", "text/html; charset=utf-8"),
            Origin + "/video.mjs" => ("AngryDesk.Video.mjs", "text/javascript; charset=utf-8"),
            _ => (null, null)
        };
        if (name is null || args.Request.Method != "GET")
        {
            args.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }

        Stream asset = typeof(VideoCallWindow).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Ingesloten videobestand ontbreekt.");
        args.Response = environment.CreateWebResourceResponse(asset, 200, "OK",
            $"Content-Type: {contentType}\r\n" +
            "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; " +
            "media-src 'self' blob:; base-uri 'none'; frame-ancestors 'none'");
    }

    private void RequestPermission(CoreWebView2PermissionRequestedEventArgs args)
    {
        args.SavesInProfile = false;
        args.State = CoreWebView2PermissionState.Deny;
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? request) ||
            request.GetLeftPart(UriPartial.Authority) != Origin)
            return;

        string? device = args.PermissionKind switch
        {
            CoreWebView2PermissionKind.Camera => "de camera",
            CoreWebView2PermissionKind.Microphone => "de microfoon",
            _ => null
        };
        if (device is not null && MessageBox.Show(this, $"Mag dit AngryDesk-gesprek {device} gebruiken?",
            "AngryDesk · Toestemming", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            args.State = CoreWebView2PermissionState.Allow;
    }
}
