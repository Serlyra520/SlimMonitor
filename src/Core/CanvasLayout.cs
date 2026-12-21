namespace SlimMonitor;

public enum CanvasStyle { Meter, Pair, Value, Stack }

public sealed record CanvasMetric : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public string Key { get; init; } = "";
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
    public bool? HideLabel { get; set; }
    public bool? HideUnit { get; set; }
    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        if (Label is { Length: > 0 } && string.IsNullOrWhiteSpace(Label)) { Label = ""; HideLabel = true; }
        if (Unit is { Length: > 0 } && string.IsNullOrWhiteSpace(Unit)) { Unit = ""; HideUnit = true; }
    }
    public string Color { get; set; } = "";
    public int Size { get; set; } = 12;
    public CanvasStyle Style { get; set; }
    public Rectangle Bounds { get; set; }

    public void Place(Rectangle r, CanvasLayout canvas)
    {
        int w = Math.Max(1, canvas.Width), h = Math.Max(1, canvas.Height);
        int width = Math.Clamp(r.Width, Math.Min(56, w), w);
        int height = Math.Clamp(r.Height, Math.Min(24, h), h);
        Bounds = new Rectangle(Math.Clamp(r.X, 0, w - width), Math.Clamp(r.Y, 0, h - height), width, height);
    }
}

public sealed record CanvasLayout
{
    public int Width { get; set; } = 320;
    public int Height { get; set; } = 232;
    public string Background { get; set; } = "";
    public bool Snap { get; set; } = true;
    public List<CanvasMetric> Items { get; set; } =
    [
        new() { Key = "CPU.Load", Bounds = new(12,12,144,76), Style = CanvasStyle.Stack, Size = 20 },
        new() { Key = "GPU.Load", Bounds = new(164,12,144,76), Style = CanvasStyle.Stack, Size = 20 },
        new() { Key = "MEM.Load", Bounds = new(12,96,296,44) },
        new() { Key = "CPU.Temp", Bounds = new(12,148,144,32), Style = CanvasStyle.Pair },
        new() { Key = "GPU.Temp", Bounds = new(164,148,144,32), Style = CanvasStyle.Pair },
        new() { Key = "NET.Down", Bounds = new(12,188,144,32), Style = CanvasStyle.Pair },
        new() { Key = "NET.Up", Bounds = new(164,188,144,32), Style = CanvasStyle.Pair }
    ];

    public CanvasLayout Copy() => this with { Items = Items.Select(item => item with { }).ToList() };

    public void Fit()
    {
        Width = Math.Clamp(Width, 100, 1600);
        Height = Math.Clamp(Height, 40, 1200);
        foreach (var item in Items)
        {
            item.Size = Math.Clamp(item.Size, 9, 60);
            item.Place(item.Bounds, this);
        }
    }
}
