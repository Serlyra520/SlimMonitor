using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SlimMonitor.src.Core
{
    public static class LanguageManager
    {
        public static string CurrentLang { get; private set; } = "zh";
        private static volatile Dictionary<string, string> _texts = new();

        // ★★★ 1. 新增：用户自定义覆盖字典 ★★★
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _overrides = new();

        internal static string Normalize(string? language)
        {
            var code = string.IsNullOrWhiteSpace(language)
                ? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : language.Trim();
            return code.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
                   code.StartsWith("zh-", StringComparison.OrdinalIgnoreCase) ||
                   code.StartsWith("zh_", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";
        }

        public static void Load(string langCode)
        {
            langCode = Normalize(langCode);
            if (CurrentLang == langCode && _texts.Count != 0) return;

            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "resources", "lang", langCode + ".json");
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                _texts = Flatten(doc.RootElement);
                System.Globalization.CultureInfo.CurrentUICulture =
                    System.Globalization.CultureInfo.GetCultureInfo(langCode == "zh" ? "zh-CN" : "en-US");
                CurrentLang = langCode;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DiagnosticsLog.Write("Language", ex);
            }
        }

        // ★★★ 2. 新增：注入/清除覆盖的方法 ★★★
        public static void SetOverride(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (string.IsNullOrEmpty(value))
            {
                if (_overrides.ContainsKey(key)) _overrides.TryRemove(key, out _);
            }
            else
            {
                _overrides[key] = value;
            }
        }

        public static void ClearOverrides() => _overrides.Clear();

        // [新增] 获取原始翻译值（这是基础逻辑）
        public static string GetOriginal(string key)
        {
            // 1. 查原始字典
            if (_texts.TryGetValue(key, out var val)) return val;

            // 2. 没找到则回退到 Key 的后缀
            int dot = key.IndexOf('.');
            return dot >= 0 ? key[(dot + 1)..] : key;
        }
        public static string T(string key)         
        {
            // 1. 优先检查用户自定义覆盖
            if (_overrides.TryGetValue(key, out var overrideVal)) return overrideVal;

            // 2. 没有覆盖，就直接复用基础逻辑并驻留结果
            return GetOriginal(key);
        }

        // ★★★ 优化: Intern 驻留 Key 字符串，防止 Items.CPU.XXX 重复 ★★★
        private static Dictionary<string, string> Flatten(JsonElement element, string prefix = "")
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in element.EnumerateObject())
            {
                // 同样驻留 Key
                string fullKey = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in Flatten(prop.Value, fullKey))
                        dict[kv.Key] = kv.Value;
                }
                else
                {
                    dict[UIUtils.Intern(fullKey)] = UIUtils.Intern(prop.Value.GetString() ?? "");
                }
            }
            return dict;
        }
    }
}