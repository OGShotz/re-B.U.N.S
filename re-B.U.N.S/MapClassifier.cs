using System.Text.Json;
using Cv = OpenCvSharp;

namespace ReBuns;

// Linear classifier trained on square-root-normalized BGR histograms from labeled game captures.
sealed class MapClassifier
{
    sealed record Model(float[] Weights, double Bias);
    static readonly Lazy<Model> Parameters = new(() =>
    {
        using var stream = typeof(MapClassifier).Assembly.GetManifestResourceStream("Hud/map.json");
        return JsonSerializer.Deserialize<Model>(stream!);
    });
    readonly int[] _bins = new int[512];

    public unsafe bool IsMap(Cv.Mat frame)
    {
        using var small = new Cv.Mat();
        Cv.Cv2.Resize(frame, small, new Cv.Size(96, 54), 0, 0, Cv.InterpolationFlags.Area);
        Array.Clear(_bins);
        for (int y = 0; y < small.Rows; y++)
        {
            byte* pixel = (byte*)small.Ptr(y);
            for (int x = 0; x < small.Cols; x++, pixel += 4)
                _bins[(pixel[2] >> 5) * 64 + (pixel[1] >> 5) * 8 + (pixel[0] >> 5)]++;
        }
        var model = Parameters.Value;
        double score = model.Bias;
        for (int i = 0; i < _bins.Length; i++)
            score += model.Weights[i] * Math.Sqrt(_bins[i] / (96.0 * 54));
        return score > 0.25;
    }
}

// A manual toggle while the map is visible lasts until the detector sees it close.
sealed class MapControls
{
    bool _manual, _detected, _suppressed;
    int _votes;
    long _last;

    public void Reset()
    {
        lock (this) { _manual = _detected = _suppressed = false; _votes = 0; _last = 0; }
    }

    void Expire(long now, bool enabled)
    {
        if (!enabled || now - _last > 1500) { _detected = _suppressed = false; _votes = 0; }
    }

    public bool Active(long now, bool enabled)
    {
        lock (this) { Expire(now, enabled); return _manual || (_detected && !_suppressed); }
    }

    public void Toggle(long now, bool enabled)
    {
        lock (this)
        {
            Expire(now, enabled);
            if (_detected) _suppressed = !_suppressed;
            else _manual = !_manual;
        }
    }

    public void Observe(bool map, long now)
    {
        lock (this)
        {
            Expire(now, true);
            _last = now;
            _votes = map == _detected ? 0 : _votes + 1;
            if (_votes < 3) return;
            _detected = map;
            _suppressed = _manual = false;
            _votes = 0;
        }
    }
}
