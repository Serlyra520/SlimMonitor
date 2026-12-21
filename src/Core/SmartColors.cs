namespace SlimMonitor.src.Core;

// 根据背景生成配色。名称使用低彩度的中性色，数字使用与名称错开明度的高彩度色。
internal static class SmartColors
{
    internal static ColorConfig Create(bool light, int hue, int tone)
    {
        double t = Math.Clamp(tone, 0, 10) / 10d;
        int accent = hue is < 105 or > 335 ? (hue + 180) % 360 : hue;
        return new ColorConfig
        {
            Background = Ink(light ? .925 + .052 * t : .165 + .14 * t, .024, hue),
            GroupBackground = Ink(light ? .98 + .015 * t : .219 + .14 * t, .013, hue),
            TextPrimary = Ink(light ? .285 + .035 * t : .768 + .04 * t, .021, hue),
            TextTitle = Ink(light ? .22 : .97, .03, hue),
            TextGroup = Ink(light ? .395 : .86, .13, accent),
            ValueSafe = Ink(light ? .45 + .02 * t : .922 + .04 * t, .16, accent),
            ValueWarn = Ink(light ? .445 : .895, .16, 76),
            ValueCrit = Ink(light ? .445 : .825, .195, 18),
            BarBackground = Ink(light ? .90 : .36, .021, hue),
            BarLow = Ink(light ? .50 : .79, .16, accent),
            BarMid = Ink(light ? .51 : .82, .17, 76),
            BarHigh = Ink(light ? .51 : .76, .20, 18)
        };
    }

    // OKLCH → 线性 sRGB。超出屏幕色域时收窄彩度，保留明度与色相。
    private static string Ink(double l, double chroma, int hue)
    {
        var (sin, cos) = Math.SinCos(hue * Math.PI / 180);
        static double Cube(double x) => x * x * x;
        static int Channel(double x) => (int)Math.Round(255 * (x <= .0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - .055));

        l = double.IsFinite(l) ? Math.Clamp(l, 0, 1) : .5;
        for (int attempt = 0; attempt < 96; attempt++)
        {
            double a = chroma * cos, b = chroma * sin;
            double x = Cube(l + .3963377774 * a + .2158037573 * b);
            double y = Cube(l - .1055613458 * a - .0638541728 * b);
            double z = Cube(l - .0894841775 * a - 1.291485548 * b);
            double red = 4.0767416621 * x - 3.3077115913 * y + .2309699292 * z;
            double green = -1.2684380046 * x + 2.6097574011 * y - .3413193965 * z;
            double blue = -.0041960863 * x - .7034186147 * y + 1.707614701 * z;
            if (red is >= 0 and <= 1 && green is >= 0 and <= 1 && blue is >= 0 and <= 1)
                return $"#{Channel(red):X2}{Channel(green):X2}{Channel(blue):X2}";
            chroma *= .90;
        }
        return l > .5 ? "#FFFFFF" : "#000000";
    }
}
