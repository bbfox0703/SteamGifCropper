using ImageMagick;
using System;

namespace GifProcessorApp
{
    // Frame-building helpers shared by the effect and morph partials.
    public static partial class GifProcessor
    {
        // Number of synthesised frames that fill `seconds` at `fps` (paired with GifTiming.FrameDelayCs).
        private static int SynthesisedFrameCount(double seconds, int fps) =>
            Math.Max(1, (int)Math.Round(Math.Max(0.1, seconds) * GifTiming.ClampFps(fps)));

        // Start time (seconds) of every frame, and the total length.
        private static double[] FrameStartSeconds(MagickImageCollection source, out double totalSeconds)
        {
            var starts = new double[source.Count];
            long elapsedCs = 0;
            for (int i = 0; i < starts.Length; i++)
            {
                starts[i] = elapsedCs / 100.0;
                elapsedCs += source[i].AnimationDelay;
            }
            totalSeconds = elapsedCs / 100.0;
            return starts;
        }

        // Builds an animation from `count` frames made by `createFrame`, which returns a new image and its
        // delay. Frames get uniform page/dispose metadata so Optimize works on any mix of rendered and
        // cloned frames. If a frame fails, those already built are released at once.
        internal static MagickImageCollection BuildFrames(GifToolMainForm mainForm, string statusText, int count,
            Func<int, (IMagickImage<byte> Frame, int DelayCs)> createFrame)
        {
            SetStatusText(mainForm, statusText);
            var result = new MagickImageCollection();
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var (frame, delayCs) = createFrame(i);
                    result.Add(frame);
                    frame.ResetPage();
                    frame.AnimationDelay = (uint)delayCs;
                    frame.AnimationTicksPerSecond = 100;
                    frame.GifDisposeMethod = GifDisposeMethod.Background;

                    int built = i + 1;
                    if (built % 5 == 0 || built == count)
                    {
                        SetProgressBar(mainForm.pBarTaskStatus, built * 100 / count, 100);
                    }
                }
                result[0].AnimationIterations = 0; // loop forever, even if the source plays only once
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        // The effect is mixed onto the live footage: same frames and timing as the source.
        private static MagickImageCollection BuildPlayAlong(GifToolMainForm mainForm, string statusText,
            MagickImageCollection source, Func<int, IMagickImage<byte>> renderFrame) =>
            BuildFrames(mainForm, statusText, source.Count, i => (renderFrame(i), (int)source[i].AnimationDelay));

        // `effectFrames` synthesised frames at `fps`, then (for a GIF) the whole source at its own timing.
        // renderPlay draws source frame i of that second part; by default it is a plain copy.
        private static MagickImageCollection BuildEffectThenPlay(GifToolMainForm mainForm, string statusText,
            MagickImageCollection source, bool isGif, int effectFrames, int fps,
            Func<int, IMagickImage<byte>> renderEffect, Func<int, IMagickImage<byte>> renderPlay = null)
        {
            renderPlay ??= i => source[i].Clone();
            return BuildFrames(mainForm, statusText, effectFrames + (isGif ? source.Count : 0), i =>
                i < effectFrames
                    ? (renderEffect(i), GifTiming.FrameDelayCs(i, fps))
                    : (renderPlay(i - effectFrames), (int)source[i - effectFrames].AnimationDelay));
        }

        // Replaces one rectangle of `canvas` (a copy of `source`) with the same rectangle of `source`,
        // wrap-scrolled by (rollX, rollY). Copy, not Over: the unscrolled pixels must not show through
        // transparent areas.
        private static void RollRegion(IMagickImage<byte> canvas, IMagickImage<byte> source,
            int x, int y, int width, int height, int rollX, int rollY)
        {
            if (rollX == 0 && rollY == 0) return;
            using var region = source.CloneArea(x, y, (uint)width, (uint)height);
            region.ResetPage();
            region.Roll(rollX, rollY);
            canvas.Composite(region, x, y, CompositeOperator.Copy);
        }
    }
}
