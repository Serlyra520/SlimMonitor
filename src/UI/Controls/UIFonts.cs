using System.Drawing.Text;
using System.Runtime.InteropServices;
using SlimMonitor.src.Core;

namespace SlimMonitor.src.UI.Controls;

public static class UIFonts
{
    private const string Cjk = "Microsoft YaHei UI";
    private static readonly PrivateFontCollection Collection = new();
    // GDI+ 在字体族使用期间需要保持原始字节有效。
    private static readonly List<byte[]> FontData = new();
    private static readonly FontFamily? Manrope;
    private static readonly Dictionary<(float, FontStyle, bool), Font> Faces = new();

    static UIFonts()
    {
        // TextRenderer/原生控件使用 GDI，Font 构造使用 GDI+。两者只在当前进程注册。
        foreach (var file in new[] { "Manrope-Medium.ttf", "Manrope-Bold.ttf" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "resources", "fonts", file);
            if (!File.Exists(path)) continue;
            using var fileStream = File.OpenRead(path);
            var bytes = GC.AllocateUninitializedArray<byte>(checked((int)fileStream.Length), pinned: true);
            fileStream.ReadExactly(bytes);
            IntPtr address = Marshal.UnsafeAddrOfPinnedArrayElement(bytes, 0);
            if (AddFontMemResourceEx(address, (uint)bytes.Length, IntPtr.Zero, out _) == IntPtr.Zero) continue;
            FontData.Add(bytes);
            Collection.AddMemoryFont(address, bytes.Length);
        }
        Manrope = Collection.Families.FirstOrDefault(f => f.Name == "Manrope");
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, out uint count);

    // 固定界面只使用少量字号，字体由进程共享，独立于监控主题的缓存。
    internal static float ScreenFactor { get; set; } = 1;
    public static Font For(string? text, float size = 9, FontStyle style = FontStyle.Regular)
    {
        size = MathF.Round(Theme.SafeSize(size * ScreenFactor) * 2) / 2;
        bool latin = Manrope != null && (text == null
            ? LanguageManager.CurrentLang == "en"
            : text.AsSpan().IndexOfAnyExceptInRange((char)0, (char)255) < 0);
        var key = (size, style, latin);
        lock (Faces)
        {
            if (!Faces.TryGetValue(key, out var font))
            {
                font = latin ? new Font(Manrope!, size, style) : new Font(Cjk, size, style);
                Faces[key] = font;
            }
            return font;
        }
    }

    public static Font Emphasis(string text, float size = 9) =>
        For(text, size, text.AsSpan().IndexOfAnyInRange('\u2E80', '\u9FFF') >= 0 ? FontStyle.Bold : FontStyle.Regular);

    public static Font Regular(float size) => For(null, size);
    public static Font Bold(float size) => For(null, size, FontStyle.Bold);
}
