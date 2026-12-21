using System;
using System.Drawing;
using System.Windows.Forms;
using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Controls;

namespace SlimMonitor.src.UI.SettingsPage
{
    public class ThresholdPage : GroupedSettingsPage
    {
        protected override void BuildGroups()
        {
            var grpAlert = new LiteSettingsGroup(LanguageManager.T("Editor.TemperatureAlerts"));
            
            var alert = grpAlert.AddToggle(this, "Menu.AlertTemp",
                () => Config.AlertTempEnabled, 
                v => Config.AlertTempEnabled = v);

            var limit = grpAlert.AddInt(this, "Menu.AlertThreshold", "°C",
                () => Config.AlertTempThreshold, 
                v => Config.AlertTempThreshold = v, 
                width: 80, color: UIColors.TextCrit);

            limit.Parent!.Visible = Config.AlertTempEnabled;
            alert.CheckedChanged += (_, _) => limit.Parent!.Visible = alert.Checked;
            AddGroupToPage(grpAlert);

            // === 2. Hardware ===
            var grpHardware = new LiteSettingsGroup(LanguageManager.T("Menu.GeneralHardware"));

            
            grpHardware.AddThreshold(this, LanguageManager.T("Menu.HardwareLoad"), "%", Config.Thresholds.Load);
            grpHardware.AddThreshold(this, LanguageManager.T("Menu.HardwareTemp"), "°C", Config.Thresholds.Temp);

            grpHardware.AddThreshold(this, LanguageManager.T("Items.BAT.Percent"), "%", Config.Thresholds.Battery);
            AddGroupToPage(grpHardware);

            // === 3. Network & Disk ===
            var grpNet = new LiteSettingsGroup(LanguageManager.T("Menu.NetworkDiskSpeed"));
            
            grpNet.AddThreshold(this, LanguageManager.T("Menu.DiskIOSpeed"), "MB/s", Config.Thresholds.DiskIOMB);
            grpNet.AddThreshold(this, LanguageManager.T("Menu.UploadSpeed"), "MB/s", Config.Thresholds.NetUpMB);
            grpNet.AddThreshold(this, LanguageManager.T("Menu.DownloadSpeed"), "MB/s", Config.Thresholds.NetDownMB);

            AddGroupToPage(grpNet);

            // === 4. Data Usage ===
            var grpData = new LiteSettingsGroup(LanguageManager.T("Menu.DailyTraffic"));

            grpData.AddThreshold(this, LanguageManager.T("Items.DATA.DayUp"), "MB", Config.Thresholds.DataUpMB);
            grpData.AddThreshold(this, LanguageManager.T("Items.DATA.DayDown"), "MB", Config.Thresholds.DataDownMB);

            grpData.CollapseInitially();
            AddGroupToPage(grpData);
        }
    }
}
