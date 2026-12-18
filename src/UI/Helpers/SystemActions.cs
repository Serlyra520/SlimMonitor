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
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开链接: " + ex.Message);
            }
        }
    }
}
