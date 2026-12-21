using System.Runtime.InteropServices;
using System.Xml.Linq;
using SlimMonitor.Core;

namespace SlimMonitor.SystemServices
{
    public static class AutoStart
    {
        private static string TaskName => AppPaths.Installed ? "SlimMonitor.Installed.AutoStart"
            : "SlimMonitor_" + Program.MutexName(AppContext.BaseDirectory).Split('_')[1] + "_AutoStart";

        // 任务计划程序的 COM 接口直接使用 Unicode，不经控制台代码页转码。
        private static T WithRoot<T>(Func<dynamic, T> action)
        {
            var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
            dynamic service = Activator.CreateInstance(type)!;
            try
            {
                service.Connect();
                dynamic root = service.GetFolder(@"\");
                try { return action(root); }
                finally { Marshal.ReleaseComObject(root); }
            }
            finally { Marshal.ReleaseComObject(service); }
        }

        public static void Set(bool enabled)
        {
            string path = Environment.ProcessPath ?? throw new InvalidOperationException("SlimMonitor.exe");
            if (!enabled) { Remove(TaskName); return; }
            if (IsEnabledForCurrentExe(path)) return;
            string? root = Path.GetPathRoot(path);
            if (new Uri(path).IsUnc || root != null && new DriveInfo(root).DriveType == DriveType.Network)
                throw new InvalidOperationException(LanguageManager.T("Editor.LocalTask"));
            WithRoot<bool>(folder =>
            {
                const int createOrUpdate = 6, interactiveToken = 3;
                object registered = folder.RegisterTask(TaskName, GetTaskXml(path).ToString(), createOrUpdate,
                    null, null, interactiveToken, null);
                Marshal.ReleaseComObject(registered);
                return true;
            });
        }

        private static void Remove(string name)
        {
            try { WithRoot<bool>(folder => { folder.DeleteTask(name, 0); return true; }); }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002))
            {
                // 用户已从任务计划程序删除了任务，目标状态已经满足。
            }
        }

        internal static bool RestoreInstalled(string exePath)
        {
            if (IsEnabledForCurrentExe(exePath)) return true;
            string legacy = AppPaths.Installed ? "LiteMonitor.Installed.AutoStart" : "SlimMonitor_AutoStart";
            string oldExe = AppPaths.Installed ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "LiteMonitor", "LiteMonitor.exe") : exePath;
            if ((AppPaths.Installed && File.Exists(oldExe)) || !IsEnabledForCurrentExe(oldExe, legacy)) return false;
            Set(true);
            if (!IsEnabledForCurrentExe(exePath)) return false;
            Remove(legacy);
            return true;
        }

        internal static bool IsEnabledForCurrentExe(string exePath, string? name = null)
        {
            try
            {
                string xml = WithRoot<string>(folder =>
                {
                    dynamic task = folder.GetTask(name ?? TaskName);
                    try { return (string)task.Xml; }
                    finally { Marshal.ReleaseComObject(task); }
                });
                var doc = XDocument.Parse(xml);
                var command = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "Command")?.Value;
                var enabled = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "Enabled" &&
                    x.Parent?.Name.LocalName == "Settings")?.Value;
                return !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(command?.Trim('"'), exePath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002)) { return false; }
        }

        private static XDocument GetTaskXml(string exePath)
        {
            // 细节保留：获取工作目录，对应你原始代码的 /STRTIN
            string exeDir = Path.GetDirectoryName(exePath)!;

            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

            // 使用 XDocument 构建 XML
            // 自动处理特殊字符转义（如路径中的 & ' 等）
            var doc = new XDocument(
                new XElement(ns + "Task",
                    new XAttribute("version", "1.2"),
                    new XElement(ns + "RegistrationInfo",
                        new XElement(ns + "Description", "SlimMonitor Auto Start")
                    ),
                    new XElement(ns + "Triggers",
                        new XElement(ns + "LogonTrigger",
                            new XElement(ns + "Enabled", "true"),
                            new XElement(ns + "Delay", "PT5S")
                        )
                    ),
                    new XElement(ns + "Principals",
                        new XElement(ns + "Principal",
                            new XAttribute("id", "Author"),
                            new XElement(ns + "LogonType", "InteractiveToken"),
                            new XElement(ns + "RunLevel", "HighestAvailable")
                        )
                    ),
                    new XElement(ns + "Settings",
                        new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                        new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                        new XElement(ns + "StopIfGoingOnBatteries", "false"),
                        new XElement(ns + "AllowHardTerminate", "true"),
                        new XElement(ns + "StartWhenAvailable", "false"),
                        new XElement(ns + "RunOnlyIfNetworkAvailable", "false"),
                        new XElement(ns + "IdleSettings",
                            new XElement(ns + "StopOnIdleEnd", "true"),
                            new XElement(ns + "RestartOnIdle", "false")
                        ),
                        new XElement(ns + "AllowStartOnDemand", "true"),
                        new XElement(ns + "Enabled", "true"),
                        new XElement(ns + "Hidden", "false"),
                        new XElement(ns + "RunOnlyIfIdle", "false"),
                        new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                        new XElement(ns + "Priority", "7")
                    ),
                    new XElement(ns + "Actions",
                        new XAttribute("Context", "Author"),
                        new XElement(ns + "Exec",
                            new XElement(ns + "Command", exePath),
                            new XElement(ns + "WorkingDirectory", exeDir)
                        )
                    )
                )
            );

            return doc;
        }

        // 原 EscapeXml 方法已移除，因 XDocument 会自动处理转义
    }
}
