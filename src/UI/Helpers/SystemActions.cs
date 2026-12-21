using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace SlimMonitor.src.UI.Helpers
{
    public static class SystemActions
    {
        /// <summary>
        /// 打开 URL
        /// </summary>
        public static void OpenUrl(string url)
        {
            string installer = Path.Combine(AppContext.BaseDirectory, "resources", "PawnIO_setup.exe");
            if (!string.Equals(url, installer, StringComparison.OrdinalIgnoreCase) &&
                !(Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps && address.Host.Length != 0))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "SlimMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
