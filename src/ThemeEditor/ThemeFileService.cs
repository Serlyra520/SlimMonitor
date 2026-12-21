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
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        internal static bool IsValidName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
                name.Length > 120 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.Contains('/') || name.Contains('\\') || ThemeManager.IsPreset(name)) return false;
            string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            return stem is not ("CON" or "AUX" or "PRN" or "NUL" or "CONIN$" or "CONOUT$") &&
                !(stem.Length == 4 && stem[..3] is "COM" or "LPT" && "123456789¹²³".Contains(stem[3]));
        }

        private static string CustomPath(string name) => IsValidName(name)
            ? Path.Combine(Dir, name + ".json") : throw new ArgumentException(LanguageManager.T("Editor.InvalidName"));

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
            string path = CustomPath(name);
            string json = JsonSerializer.Serialize(theme, Options);

            SafeWrite(path, json);
        }

        /// <summary>
        /// 新建主题（复制模板）
        /// </summary>
        public static void CreateTheme(string name)
        {
            string path = CustomPath(name);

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
            string srcPath = CustomPath(src);
            string dstPath = CustomPath(dst);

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
            string path = CustomPath(name);
            if (File.Exists(path))
                File.Delete(path);
        }

        /// <summary>
        /// 安全写入（避免 JSON 写坏）
        /// </summary>
        private static void SafeWrite(string path, string content)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, content);
                File.Move(tmp, path, true);
            }
            finally { File.Delete(tmp); }
        }
    }
}
