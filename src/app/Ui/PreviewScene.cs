using System.Diagnostics;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using GpuKontrol.Osd;

namespace GpuKontrol.Ui;

/// <summary>OSD önizlemesinin arkasında dönen hafif 3D sahne. Yalnızca görünürken çizer ve kare sürelerini ölçer.</summary>
internal sealed class PreviewScene : Grid
{
    readonly List<AxisAngleRotation3D> _spin = new();
    readonly Stopwatch _clock = new();
    readonly Queue<float> _frames = new();
    TimeSpan _lastRender; double _last;

    public PreviewScene(double width, double height)
    {
        Width = width; Height = height; IsHitTestVisible = false;
        var mesh = new MeshGeometry3D();
        Point3D P(int i) => new((i & 1) - 0.5, ((i >> 1) & 1) - 0.5, ((i >> 2) & 1) - 0.5);
        foreach (var f in new[] { new[] { 4, 5, 7, 6 }, new[] { 1, 0, 2, 3 }, new[] { 5, 1, 3, 7 }, new[] { 0, 4, 6, 2 }, new[] { 6, 7, 3, 2 }, new[] { 0, 1, 5, 4 } })
        {
            int n = mesh.Positions.Count;
            foreach (var i in f) mesh.Positions.Add(P(i));
            foreach (var k in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(n + k);
        }
        var colors = new[] { Color.FromRgb(0xFF, 0x5A, 0x5F), Color.FromRgb(0x4D, 0xA3, 0xFF), Color.FromRgb(0xB0, 0x7C, 0xFF), Color.FromRgb(0x3F, 0xD0, 0x8A) };
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x50)));
        scene.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-0.4, -0.6, -1)));
        var rnd = new Random(7);
        for (int i = 0; i < 160; i++)
        {
            var spin = new AxisAngleRotation3D(new Vector3D(rnd.NextDouble() - 0.5, rnd.NextDouble() + 0.1, rnd.NextDouble() - 0.5), rnd.Next(360));
            var t = new Transform3DGroup();
            t.Children.Add(new RotateTransform3D(spin));
            t.Children.Add(new TranslateTransform3D(rnd.NextDouble() * 24 - 12, rnd.NextDouble() * 14 - 7, -rnd.NextDouble() * 18));
            scene.Children.Add(new GeometryModel3D(mesh, new DiffuseMaterial(new SolidColorBrush(colors[i % 4]) { Opacity = 0.75 })) { Transform = t });
            _spin.Add(spin);
        }
        var view = new Viewport3D { Camera = new PerspectiveCamera(new Point3D(0, 0, 14), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 60) };
        view.Children.Add(new ModelVisual3D { Content = scene });
        Children.Add(view);
        IsVisibleChanged += (_, e) =>
        {
            CompositionTarget.Rendering -= Frame;
            if ((bool)e.NewValue) { _frames.Clear(); _last = 0; _clock.Restart(); CompositionTarget.Rendering += Frame; }
        };
    }

    void Frame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == _lastRender) return;                    // aynı kare için ikinci çağrı
        _lastRender = at;
        double now = _clock.Elapsed.TotalMilliseconds, dt = now - _last; _last = now;
        if (dt > 0 && dt < 500) { _frames.Enqueue((float)dt); if (_frames.Count > 240) _frames.Dequeue(); }
        foreach (var s in _spin) s.Angle = (s.Angle + dt * 0.04) % 360;
    }

    public float[] FrameTimes => _frames.ToArray();
}

/// <summary>Oyun bağlı değilken FPS değerlerini önizleme sahnesinin gerçek karelerinden verir; sensörler canlıdır.</summary>
internal sealed class PreviewValues : IOsdValues
{
    readonly IOsdValues _live; readonly PreviewScene _scene;
    public PreviewValues(IOsdValues live, PreviewScene scene) { _live = live; _scene = scene; }
    static bool Game => App.Link.Read().Active;

    string? Fps(OsdStat s)
    {
        var f = _scene.FrameTimes; if (f.Length < 2) return null;
        var c = CultureInfo.InvariantCulture;
        double Low(double share) { var w = f.OrderByDescending(x => x).Take(Math.Max(1, (int)(f.Length * share))); return 1000 / w.Average(); }
        return s switch
        {
            OsdStat.Fps => (1000 / f.TakeLast(60).Average()).ToString("0", c), OsdStat.AvgFps => (1000 / f.Average()).ToString("0", c),
            OsdStat.Low1 => Low(0.01).ToString("0", c), OsdStat.Low01 => Low(0.001).ToString("0", c), _ => f[^1].ToString("0.0", c)
        };
    }

    static bool IsFps(OsdStat s) => s is OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 or OsdStat.Frametime;
    public string? Get(OsdStat s) => Game || !IsFps(s) ? _live.Get(s) : Fps(s) is string v ? (s == OsdStat.Frametime ? v + " ms" : v) : null;
    public (string Num, string Unit)? Compact(OsdStat s) => Game || !IsFps(s) ? _live.Compact(s)
        : Fps(s) is string v ? (v, s switch { OsdStat.Fps => "FPS", OsdStat.AvgFps => Core.Loc.Lang == "tr" ? "ORT" : "AVG", OsdStat.Low1 => Core.Loc.Lang == "tr" ? "%1L" : "1%L", OsdStat.Low01 => Core.Loc.Lang == "tr" ? "%0,1L" : "0.1%L", _ => "ms" }) : null;
    public float[]? Frametimes() => Game ? _live.Frametimes() : _scene.FrameTimes is { Length: >= 2 } f ? f.TakeLast(120).ToArray() : null;
    public string ApiName() => Game ? _live.ApiName() : "D3D9";
}
