using System;
using System.Collections.Generic;
using System.Linq;

namespace GifProcessorApp
{
    // Pure frame-timing math in GIF centiseconds (1/100 s), free of Magick/WinForms so it is unit-testable.
    // GifProcessor.LoadCoalesced normalises every loaded animation to 100 ticks/second with no zero
    // delays, so engine code can treat AnimationDelay as centiseconds.
    public static class GifTiming
    {
        // Browsers (and Steam) play a frame whose delay is 0 at 10 cs.
        public const int DefaultDelayCs = 10;

        // A 1 cs delay is also played at 10 cs, so 2 cs (50 fps) is the fastest usable rate.
        public const int MinDelayCs = 2;
        public const int MaxFps = 100 / MinDelayCs;

        public static int ClampFps(int fps) => Math.Clamp(fps, 1, MaxFps);

        // One constant delay for `fps`. Its real rate is 100/delay, which may differ from fps.
        public static int DelayForFps(int fps) =>
            Math.Max(MinDelayCs, (int)Math.Round(100.0 / Math.Max(1, fps), MidpointRounding.AwayFromZero));

        // Delay of synthesised frame `index` at `fps`, spreading the rounding error over the frames so
        // that n frames last n/fps seconds (to within 1 cs) even when fps does not divide 100.
        public static int FrameDelayCs(int index, int fps)
        {
            double step = 100.0 / ClampFps(fps);
            return (int)(Math.Round((index + 1) * step, MidpointRounding.AwayFromZero)
                       - Math.Round(index * step, MidpointRounding.AwayFromZero));
        }

        // Converts delays in arbitrary ticks to centiseconds. Rounding is cumulative (no drift) and zero
        // delays become DefaultDelayCs.
        public static int[] ToCentiseconds(IReadOnlyList<(long Delay, int TicksPerSecond)> delays)
        {
            var result = new int[delays.Count];
            double exact = 0;
            long emitted = 0;
            for (int i = 0; i < result.Length; i++)
            {
                var (delay, ticks) = delays[i];
                exact += delay <= 0 ? DefaultDelayCs : delay * 100.0 / (ticks > 0 ? ticks : 100);
                long end = Math.Max(emitted + 1, (long)Math.Round(exact, MidpointRounding.AwayFromZero));
                result[i] = (int)(end - emitted);
                emitted = end;
            }
            return result;
        }

        // Index of the frame on screen at `elapsedCs`. Past the end the animation loops, or holds its last
        // frame when loop is false.
        public static int FrameIndexAt(IReadOnlyList<int> delaysCs, long elapsedCs, bool loop = true)
        {
            int n = delaysCs.Count;
            if (n == 0) return 0;
            long total = delaysCs.Sum(d => (long)d);
            if (total <= 0 || elapsedCs < 0) return 0;
            if (elapsedCs >= total)
            {
                if (!loop) return n - 1;
                elapsedCs %= total;
            }
            long end = 0;
            for (int i = 0; i < n; i++)
            {
                end += delaysCs[i];
                if (elapsedCs < end) return i;
            }
            return n - 1;
        }

        // Resamples an animation to a constant delay without changing its speed: entry k is the source
        // frame on screen at k * targetDelayCs. The length is preserved to within half a target frame.
        public static int[] ResampleIndices(IReadOnlyList<int> delaysCs, int targetDelayCs)
        {
            if (delaysCs.Count == 0) return Array.Empty<int>();
            int step = Math.Max(1, targetDelayCs);
            long total = delaysCs.Sum(d => (long)d);
            int count = Math.Max(1, (int)Math.Round((double)total / step, MidpointRounding.AwayFromZero));
            var result = new int[count];
            for (int k = 0; k < count; k++)
            {
                result[k] = FrameIndexAt(delaysCs, (long)k * step, loop: false);
            }
            return result;
        }

        // Shared timeline for clips shown side by side, each at its own speed. It lasts as long as the
        // shortest animation; stills (one frame) just hold. Steps start at every frame change of any clip,
        // except that a change closer than MinDelayCs to the previous step is shown together with it.
        public static List<(int DelayCs, int[] FrameIndices)> AlignClips(IReadOnlyList<int[]> clips)
        {
            var animated = clips.Where(c => c.Length > 1).ToList();
            long total = animated.Count > 0
                ? animated.Min(c => c.Sum(d => (long)d))
                : clips.Max(c => c.Sum(d => (long)d));
            if (total <= 0) total = DefaultDelayCs;

            var boundaries = new SortedSet<long> { 0 };
            foreach (var clip in animated)
            {
                long t = 0;
                foreach (int d in clip)
                {
                    t += d;
                    if (t >= total) break;
                    boundaries.Add(t);
                }
            }

            var starts = new List<long>();
            foreach (long t in boundaries)
            {
                if (starts.Count == 0 || (t - starts[^1] >= MinDelayCs && total - t >= MinDelayCs)) starts.Add(t);
            }

            var steps = new List<(int, int[])>(starts.Count);
            for (int i = 0; i < starts.Count; i++)
            {
                long end = i + 1 < starts.Count ? starts[i + 1] : total;
                long shown = Math.Min(starts[i] + MinDelayCs - 1, end - 1); // includes the changes folded into this step
                steps.Add(((int)(end - starts[i]), clips.Select(c => FrameIndexAt(c, shown, loop: false)).ToArray()));
            }
            return steps;
        }
    }
}
