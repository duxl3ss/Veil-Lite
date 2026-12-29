namespace Veil.Windows.Tests;

internal static class PlaybackPulseTests
{
    internal static void Run()
    {
        static void Check(bool result, string scenario)
        {
            if (!result) throw new InvalidOperationException("Playback pulse: " + scenario);
        }

        // Feed synthetic meter values only. No device or audio session is needed.
        foreach (int fps in new[] { 30, 60, 120 })
        {
            var envelope = new PlaybackPulse.Envelope();
            double dt = 1d / fps;
            PlaybackPulse.Sample Step(float? value) => envelope.Advance(value, dt);
            Check(Step(0) == default && Step(float.NaN) == default, "silent floor");
            var first = Step(.6f);
            Check(first.Level is > 0 and < .5 && first.Beat is > 0 and < .7, "soft attack");
            for (int i = 1; i < fps; i++) Step(fps == 120 && i % 2 == 1 ? null : .6f);
            var held = Step(.6f);
            Check(held.Level is > .7 and < .8 && held.Beat < .01, "no repeat on held sound");
            for (int count = 0; count < 3; count++)
            {
                for (int i = 0; i < fps / 2; i++) Step(.025f);
                var hit = Step(.82f);
                Check(hit.Beat > .15 && hit.Level > .15, "repeated onsets");
            }
            for (int i = 0; i < fps * 3; i++) Step(null);
            var quiet = Step(0);
            Check(quiet.Level < .005 && quiet.Beat < .005, "no device fades to rest");
        }
    }
}
