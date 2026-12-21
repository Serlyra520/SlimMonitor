namespace SlimMonitor.src.SystemServices;

internal sealed class FrameWindow
{
    private readonly Queue<float> _frames = new();
    private float[] _scratch = [];
    private long _last;
    private float _latest;
    private long _calculated;
    private (float? Low1, float? Low01) _lows;

    public void Add(float ms)
    {
        if (!float.IsFinite(ms) || ms <= 0) return;
        lock (_frames)
        {
            long now = Environment.TickCount64;
            if (now - _last > 5000) { _frames.Clear(); _calculated = 0; }
            _last = now;
            if (_frames.Count >= 3000) _frames.Dequeue();
            _frames.Enqueue(ms);
            _latest = ms;
        }
    }

    public float? Read(string kind)
    {
        lock (_frames)
        {
            long now = Environment.TickCount64;
            if (_frames.Count == 0 || now - _last > 3000) return null;
            if (kind == "FrameTime") return _latest;
            if (_calculated == 0 || now - _calculated >= 1000)
            {
                if (_scratch.Length < _frames.Count) Array.Resize(ref _scratch, Math.Min(3000, _frames.Count * 2));
                _frames.CopyTo(_scratch, 0);
                int count = _frames.Count;
                Array.Sort(_scratch, 0, count);
                float? Low(int divisor)
                {
                    if (count < divisor) return null;
                    int n = (count + divisor - 1) / divisor;
                    double total = 0;
                    for (int i = 1; i <= n; i++) total += _scratch[count - i];
                    return (float)(1000d * n / total);
                }
                _lows = (Low(100), Low(1000));
                _calculated = now;
            }
            return kind == "Low1" ? _lows.Low1 : _lows.Low01;
        }
    }
}
