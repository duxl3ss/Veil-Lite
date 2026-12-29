// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Numerics;

namespace Veil.Windows;

internal enum WaveScene { Idle, Tunnel, Starting, Switching, Connected, ConnectedTun, Stopping, Testing, Refreshing }
internal enum WaveAction { Select, Mode, Search, Filter, Expand, Chain, Save, Error, Cancel }

// Phase is continuous across changes. A short action temporarily modifies the
// underlying scene, so a late search or ping cannot replace the connection state.
internal sealed class WaveResponse
{
    internal readonly record struct Pose(double Speed, double Height, double Twist, Vector3 Tint)
    {
        public Pose Blend(Pose target, double fraction) => new(
            Speed + (target.Speed - Speed) * fraction,
            Height + (target.Height - Height) * fraction,
            Twist + (target.Twist - Twist) * fraction,
            Vector3.Lerp(Tint, target.Tint, (float)fraction));
    }

    static Pose Base(WaveScene scene) => scene switch
    {
        WaveScene.Tunnel => new(.75, .91, 24, new(129, 128, 248)),
        WaveScene.Starting => new(1.58, .77, -26, new(60, 186, 255)),
        WaveScene.Switching => new(1.82, 1.09, 31, new(92, 176, 255)),
        WaveScene.Connected => new(.75, 1.03, -8, new(30, 200, 201)),
        WaveScene.ConnectedTun => new(.84, 1.01, 19, new(54, 194, 240)),
        WaveScene.Stopping => new(.48, .54, -22, new(138, 155, 190)),
        WaveScene.Testing => new(1.28, .84, 28, new(54, 211, 176)),
        WaveScene.Refreshing => new(1.19, .85, -24, new(99, 164, 242)),
        _ => new(.52, 1, 0, new(72, 143, 255))
    };

    internal WaveScene Scene { get; private set; }
    internal Pose Current { get; private set; } = Base(WaveScene.Idle);
    internal double Phase { get; private set; } = 1.18;
    internal double Ripple { get; private set; }
    Pose action;
    WaveAction lastCue;
    double timeLeft, duration, sceneAge;

    internal void SetScene(WaveScene scene, bool animate)
    {
        var previous = Scene;
        bool brief = sceneAge < .18;
        Scene = scene;
        if (scene != previous)
        {
            sceneAge = 0;
            if (timeLeft <= 0 || lastCue != WaveAction.Error)
            {
                timeLeft = 0;
                // A local core may switch faster than the first animation tick.
                if (animate && brief && previous == WaveScene.Switching &&
                    scene is WaveScene.Connected or WaveScene.ConnectedTun) Respond(WaveAction.Select);
            }
        }
        if (!animate)
        {
            Current = Base(scene);
            timeLeft = Ripple = 0;
        }
    }

    internal void Respond(WaveAction cue)
    {
        // No queue. Repeated input starts from the currently displayed fold.
        if (Scene is WaveScene.Starting or WaveScene.Switching or WaveScene.Stopping &&
            cue is not (WaveAction.Error or WaveAction.Cancel)) return;
        var tone = Base(Scene).Tint;
        lastCue = cue;
        (action, duration) = cue switch
        {
            WaveAction.Mode => (new Pose(1.96, .64, Scene == WaveScene.Tunnel ? 44 : -40, tone), .68),
            WaveAction.Search => (new Pose(1.08, .68, 11, new(96, 169, 246)), .50),
            WaveAction.Filter => (new Pose(1.48, .77, -34, new(96, 174, 245)), .57),
            WaveAction.Expand => (new Pose(1.3, 1.16, 25, tone), .57),
            WaveAction.Chain => (new Pose(1.79, 1.1, 45, new(126, 151, 252)), .62),
            WaveAction.Save => (new Pose(1.36, 1.12, -14, new(66, 207, 165)), .69),
            WaveAction.Error => (new Pose(.36, .73, -20, new(246, 94, 103)), .92),
            WaveAction.Cancel => (new Pose(.4, .58, 0, new(138, 159, 190)), .56),
            _ => (new Pose(1.72, 1.14, -26, new(72, 188, 249)), .69)
        };
        timeLeft = duration;
    }

    internal void Advance(double seconds, PlaybackPulse.Sample pulse = default)
    {
        sceneAge += seconds;
        var target = Base(Scene);
        double accent = .35 * pulse.Level + .65 * pulse.Beat;
        if (accent > 0)
        {
            target = new Pose(target.Speed + .8 * accent,
                target.Height + .24 * accent, target.Twist + 25 * accent,
                Vector3.Lerp(target.Tint, new(177, 235, 255), (float)(accent * .42)));
        }
        if (timeLeft > 0)
        {
            double t = timeLeft / duration;
            target = target.Blend(action, t * (2 - t));
            timeLeft = Math.Max(0, timeLeft - seconds);
        }
        double approach = 1 - Math.Exp(-seconds * (timeLeft > 0 || accent > 0 ? 11 : 6));
        double priorSpeed = Current.Speed;
        Current = Current.Blend(target, approach);
        Phase = (Phase + seconds * (priorSpeed + Current.Speed) * .5) % Math.Tau;
        double impulse = timeLeft > 0 ? Math.Sin(Math.PI * timeLeft / duration) * action.Twist : 0;
        Ripple += (impulse + 28 * pulse.Beat - Ripple) * (1 - Math.Exp(-seconds * 20));
        if (Math.Abs(Ripple) < .001) Ripple = 0;
    }
}
