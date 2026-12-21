using SlimMonitor.Core;
using SlimMonitor.SystemServices;
using SlimMonitor.UI.Controls;
using SlimMonitor.UI.Helpers;
using static SlimMonitor.Core.UIUtils;

namespace SlimMonitor;

public class AboutForm : Form
{
    private readonly Settings _cfg = Settings.Load();
    private readonly SlimButton _check = new(T("Check"), true);
    private readonly SlimLink _download = new(T("Open"), () => SystemActions.OpenUrl(ReleaseUpdates.Releases));
    private readonly Label _status = new() { AutoSize = true, ForeColor = UIColors.TextSub };
    private static string T(string key) => LanguageManager.T("Updates." + key);

    public AboutForm()
    {
        Text = LanguageManager.T("Menu.About");
        Icon = Properties.Resources.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;

        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = S(new Size(470, 282));
        BackColor = UIColors.CardBg;
        Font = UIFonts.Regular(9);
        Controls.Add(new BrandMark { Size = S(new Size(54, 54)), Location = new Point(S(24), S(24)) });
        Controls.Add(new Label { Text = "SlimMonitor", Font = UIFonts.For("SlimMonitor", 16, FontStyle.Bold),
            ForeColor = UIColors.TextMain, AutoSize = true, Location = new Point(S(92), S(18)) });
        Controls.Add(new Label { Text = "v" + ReleaseUpdates.Current, AutoSize = true,
            ForeColor = UIColors.TextSub, Location = new Point(S(95), S(54)) });
        Controls.Add(new SlimLink("GitHub", () => SystemActions.OpenUrl(ReleaseUpdates.Project))
            { Location = new Point(S(383), S(35)) });

        void Credit(int y, string label, string name, string url)
        {
            Controls.Add(new Label { Text = label, ForeColor = UIColors.TextSub, AutoSize = true, Location = new Point(S(24), S(y)) });
            Controls.Add(new SlimLink(name, () => SystemActions.OpenUrl(url)) { Location = new Point(S(114), S(y)) });
        }
        Credit(98, T("Author"), "Serlyra", "https://github.com/Serlyra520");
        Credit(129, T("Source"), "© 2025 Diorser / LiteMonitor Project", "https://github.com/Diorser/LiteMonitor");

        var footer = new Panel { Dock = DockStyle.Bottom, Height = S(105), BackColor = UIColors.MainBg };
        _status.Location = new Point(S(24), S(16));
        _download.Location = new Point(S(24), S(60));
        _check.Location = new Point(S(446) - _check.Width, S(51));
        var lifetime = new CancellationTokenSource();
        FormClosed += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); };
        _check.Click += async (_, _) =>
        {
            _check.Enabled = false;
            _status.Text = T("Checking");
            try
            {
                var result = await ReleaseUpdates.CheckAsync(lifetime.Token);
                if (IsDisposed || lifetime.IsCancellationRequested) return;
                if (result.Tag != null) ReleaseUpdates.Remember(_cfg, result.Tag);
                ShowResult(result.Tag);
                if (result.Tag == null && result.Status is int status) _status.Text += $" (HTTP {status})";
                if (result.Tag != null)
                    foreach (var form in Application.OpenForms.OfType<MainForm>().ToArray()) form.RebuildMenus();
            }
            catch (Exception ex) { DiagnosticsLog.Write("About", ex); }
            finally { if (!IsDisposed) _check.Enabled = true; }
        };
        footer.Controls.AddRange([_status, _download, _check]);
        _check.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        _download.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        footer.Resize += (_, _) =>
        {
            _status.MaximumSize = new Size(Math.Max(1, footer.Width - 2 * _status.Left), _check.Top - _status.Top);
            _check.Left = footer.ClientSize.Width - _check.Width - _download.Left;
        };
        Controls.Add(footer);
        ShowResult(_cfg.LatestRelease);
        AcceptButton = _check;
    }

    private void ShowResult(string? tag)
    {
        _status.Text = tag == null ? T("Failed") : tag == "" ? LanguageManager.T("Details.Releases") :
            ReleaseUpdates.Available(_cfg) == null ? T("Latest") : string.Format(T("Found"), tag);
        _status.ForeColor = tag == null ? UIColors.TextWarn : UIColors.TextMain;
    }
}
