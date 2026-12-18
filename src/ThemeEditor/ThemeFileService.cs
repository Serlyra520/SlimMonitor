using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SlimMonitor.src.Core;

namespace SlimMonitor.ThemeEditor
{
    /// <summary>
    /// 管理主题文件：加载、保存、新建、复制、重命名、删除
    /// </summary>
    public static class ThemeFileService
    {
        /// <summary>
        /// 主题目录
        /// </summary>
        private static string Dir => ThemeManager.ThemeDir;

        /// <summary>
        /// 列出所有主题文件
        /// </summary>
        public static List<string> ListThemes() => ThemeManager.GetAvailableThemes().ToList();

        public static Theme LoadTheme(string name, bool automatic = false)
        {
            var theme = ThemeManager.Read(name, automatic);
            theme.BuildFonts();
            return theme;
        }

        /// <summary>
        /// 保存 Theme 对象 → JSON 文件
        /// </summary>
        public static void SaveTheme(string name, Theme theme)
        {
            string path = Path.Combine(Dir, name + ".json");
            string json = JsonSerializer.Serialize(theme, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            SafeWrite(path, json);
        }

        /// <summary>
        /// 新建主题（复制模板）
        /// </summary>
        public static void CreateTheme(string name)
        {
            string path = Path.Combine(Dir, name + ".json");

            if (File.Exists(path))
                throw new Exception("Theme already exists: " + name);

            var theme = ThemeManager.ReadPreset(ThemeManager.DefaultName);
            theme.Name = name;
            SaveTheme(name, theme);
        }

        /// <summary>
        /// 重命名主题
        /// </summary>
        public static void RenameTheme(string src, string dst)
        {
            string srcPath = Path.Combine(Dir, src + ".json");
            string dstPath = Path.Combine(Dir, dst + ".json");

            if (!File.Exists(srcPath))
                throw new FileNotFoundException("Source theme missing: " + src);

            if (File.Exists(dstPath))
                throw new Exception("Target theme already exists: " + dst);

            File.Move(srcPath, dstPath);
        }

        /// <summary>
        /// 删除主题
        /// </summary>
        public static void DeleteTheme(string name)
        {
            string path = Path.Combine(Dir, name + ".json");
            if (File.Exists(path))
                File.Delete(path);
        }

        /// <summary>
        /// 安全写入（避免 JSON 写坏）
        /// </summary>
        private static void SafeWrite(string path, string content)
        {
            string tmp = path + ".tmp";

            File.WriteAllText(tmp, content);

            File.Move(tmp, path, true);

            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
