// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Media;

namespace Veil.Windows;

// The folds are families of cubic curves. Adjacent threads share a moving
// crossing, but the near and far edges travel at different phases.
public sealed class VeilFabric : FrameworkElement
{
    static readonly LinearGradientBrush Fade = MakeFade();
    readonly WaveResponse response = new();
    readonly PlaybackPulse playback = new();
    readonly MatrixTransform placement = new();
    readonly StreamGeometry[] paths = Enumerable.Range(0, 91).Select(_ => new StreamGeometry()).ToArray();
    readonly Pen[] pens = Enumerable.Range(0, 91).Select(i =>
        new Pen(new SolidColorBrush(), i < 24 ? 2.15 : i < 64 ? 1.66 : 1.96)).ToArray();
    Color lastTint;
    TimeSpan? lastFrame;
    bool animate, listen;
    internal bool IsRunning { get; private set; }
    internal double Phase => response.Phase;
    internal WaveScene Scene => response.Scene;

    public VeilFabric()
    {
        IsVisibleChanged += (_, _) => UpdateClock();
        Unloaded += (_, _) => StopClock();
        Loaded += (_, _) => UpdateClock();
    }

    internal void Update(WaveScene scene, bool motion, bool reactToPlayback = false)
    {
        animate = motion;
        listen = reactToPlayback;
        if (!listen) playback.Stop();
        UpdateClock();
        response.SetScene(scene, IsRunning);
        if (!IsRunning) InvalidateVisual();
    }

    internal void React(WaveAction cue)
    {
        if (IsRunning) response.Respond(cue);
    }

    void UpdateClock()
    {
        if (!animate || !IsVisible || !IsLoaded) { StopClock(); return; }
        if (IsRunning) return;
        IsRunning = true;
        CompositionTarget.Rendering += Tick;
    }

    void StopClock()
    {
        if (IsRunning) CompositionTarget.Rendering -= Tick;
        lastFrame = null;
        IsRunning = false;
        playback.Stop();
    }

    void Tick(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var delta = now - (lastFrame ?? now);
        lastFrame = now;
        if (delta <= TimeSpan.Zero || ActualWidth < 1 || ActualHeight < 1) return;
        // A slow frame or display change must not jump the folds forward.
        double dt = Math.Min(1d / 30, delta.TotalSeconds);
        var pulse = listen ? playback.Advance(dt) : default;
        response.Advance(dt, pulse);
        UpdateThreads();
    }

    static LinearGradientBrush MakeFade()
    {
        var brush = new LinearGradientBrush(new GradientStopCollection {
            new(Colors.Transparent, 0), new(Color.FromArgb(8,0,0,0), .29),
            new(Color.FromArgb(205,0,0,0), .57), new(Colors.Black, .82) }, 0);
        brush.Freeze();
        return brush;
    }

    // Keep the 91 brushes and change them only when the interpolated color changes.
    void UpdateTint(System.Numerics.Vector3 tint)
    {
        var rgb = Color.FromRgb((byte)Math.Round(tint.X), (byte)Math.Round(tint.Y), (byte)Math.Round(tint.Z));
        if (lastTint == rgb) return;
        lastTint = rgb;
        void Set(int i, double white, double alpha, double shade = 1)
        {
            byte Channel(byte value) => (byte)((value + (255 - value) * white) * shade);
            ((SolidColorBrush)pens[i].Brush).Color = Color.FromArgb((byte)Math.Clamp(alpha * 1.15, 0, 255),
                Channel(rgb.R), Channel(rgb.G), Channel(rgb.B));
        }
        for (int i = 0; i < 24; i++) Set(i, 0, 23 + 16 * Math.Cos(4 * i / 23d), .84);
        for (int i = 0; i < 40; i++)
        {
            var t = i / 39d;
            Set(24 + i, .80 * t, 23 + 62 * t + 80 * Math.Pow(t, 10) + 17 * Math.Pow(1 - t, 3));
        }
        for (int i = 0; i < 27; i++)
        {
            var t = i / 26d;
            Set(64 + i, .33, 17 + 37 * t + 94 * Math.Pow(t, 8));
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        UpdateThreads();
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.PushOpacityMask(Fade);
        dc.PushTransform(placement);
        for (int j = 0; j < paths.Length; j++) dc.DrawGeometry(null, pens[j], paths[j]);
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    // WPF retains these drawings. Update only their data on each compositor frame,
    // without invalidating layout or allocating a new scene for every strand.
    void UpdateThreads()
    {
        var width = Math.Max(635, ActualWidth * .82);
        var pose = response.Current;
        UpdateTint(pose.Tint);
        placement.Matrix = new Matrix(width / 800, 0, 0, ActualHeight * pose.Height / 228,
            ActualWidth - width, ActualHeight * (1 - pose.Height) / 2);
        DrawThreads(Phase, pose.Twist, response.Ripple);
    }

    void DrawThreads(double phase, double twist, double ripple)
    {
        double a = Math.Sin(phase), b = Math.Cos(phase), c = Math.Sin(phase * 2 - .65);
        double drift = 26 * a + 8 * c + twist * .7;
        double lift = 20 * b - 8 * c + ripple * .58;
        double roll = 25 * Math.Sin(phase - 1.7) - twist * .64;
        double crest = 23 * Math.Sin(phase - 3.2) + twist * .46;
        // One antialiased stroke per band on the 800 x 228 canvas.
        for (int j = 0; j < pens.Length; j++)
        {
            using var p = paths[j].Open();
            if (j < 24)
            {
                double u = j / 23d;
                p.BeginFigure(new(0, 200 + 40 * u), false, false);
                p.BezierTo(new(290, 306 - 232 * u + lift), new(342 + drift, -46 + 100 * u + roll),
                    new(516 + drift, 85 + 48 * u + crest), true, false);
                p.BezierTo(new(660 + drift, 204 + 16 * u + crest), new(790, 180 - 300 * u - lift),
                    new(850, 120 - 140 * u - roll), true, false);
            }
            else if (j < 64)
            {
                double t = (j - 24) / 39d;
                double u = Math.Sin(t * Math.PI * .5);
                var cross = new Point(390 + drift, 190 - 51 * u + 19 * a - 13 * b * u + twist * (.5 - u));
                var tangent = new Vector(154 - 12 * c, -113 + 68 * u + 37 * b - ripple);
                p.BeginFigure(new(-60, 174 - 44 * u), false, false);
                p.BezierTo(new(117, 170 - 112 * u - lift), cross - tangent, cross, true, false);
                var knot = new Point(696 - drift, 52 + 109 * u + roll + 8 * c * u);
                var slope = new Vector(89 + 12 * a, 78 - 94 * u + 30 * a);
                p.BezierTo(cross + tangent, knot - slope * 1.72, knot, true, false);
                p.BezierTo(knot + slope, new(791, 140 - 61 * u - crest),
                    new(865, 94 - 108 * u - crest), true, false);
            }
            else
            {
                double u = Math.Sin((j - 64) * 1.52 / 26);
                var peak = new Point(518 - drift, 171 - 59 * u + lift + crest * u * .48);
                var tangent = new Vector(138, -72 + 101 * u + 31 * a);
                p.BeginFigure(new(45, 235), false, false);
                p.BezierTo(new(341, 255 - 60 * u - drift), peak - tangent, peak, true, false);
                p.BezierTo(peak + tangent, new(691 + drift, 302 - 263 * u + roll),
                    new(838, 196 - 154 * u - lift), true, false);
            }
        }
    }
}
