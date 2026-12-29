#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using ImageMagick;

namespace GifProcessorApp
{
    /// <summary>
    /// Generates the frames of a transition between two GIF clips.
    ///
    /// DYNAMIC (overlap) model: a transition consumes the last N frames of the outgoing clip and the
    /// first N frames of the incoming clip. For transition frame i, the outgoing clip's frame
    /// (count-N+i) is blended with the incoming clip's frame i — so BOTH clips keep playing through the
    /// transition instead of freezing on a single boundary frame. The concatenation assembler trims
    /// those N frames from each side so they are shown once (the overlap shortens the total length by N
    /// frames per transition).
    /// </summary>
    public static class TransitionGenerator
    {
        /// <summary>
        /// Frame count of each transition between consecutive clips (entry i joins clip i and i+1), for
        /// clips that all have a constant frame delay. A transition never exceeds either of its clips, and
        /// the two transitions of a middle clip share its frames, so no frame is used twice.
        /// </summary>
        public static int[] GetFrameCounts(float durationSeconds, int delayCs, int[] clipLengths)
        {
            var counts = new int[Math.Max(0, clipLengths.Length - 1)];
            if (durationSeconds <= 0f || delayCs <= 0) return counts;

            int wanted = Math.Max(1, (int)Math.Round(durationSeconds * 100.0 / delayCs));
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] = Math.Min(wanted, Math.Min(clipLengths[i], clipLengths[i + 1]));
            }

            for (int i = 1; i < counts.Length; i++)
            {
                int available = clipLengths[i];
                if (counts[i - 1] + counts[i] > available)
                {
                    counts[i - 1] = Math.Min(counts[i - 1], (available + 1) / 2);
                    counts[i] = Math.Min(counts[i], available - counts[i - 1]);
                }
            }
            return counts;
        }

        /// <summary>
        /// Renders the transition one frame at a time, on a width x height canvas. The caller owns the frames.
        /// </summary>
        public static IEnumerable<MagickImage> RenderTransition(MagickImageCollection fromClip, MagickImageCollection toClip,
            TransitionType transitionType, int frames, int delayCs, int width, int height)
        {
            double maxRadius = Math.Sqrt((width / 2.0) * (width / 2.0) + (height / 2.0) * (height / 2.0));

            // Per-transition state that must stay stable across frames.
            byte[] dissolveThresholds = null;
            if (transitionType == TransitionType.Dissolve)
            {
                dissolveThresholds = new byte[width * height];
                // Fixed seed so the mask is reproducible (and identical between runs of the same job).
                new Random(20240601).NextBytes(dissolveThresholds);
            }

            var rippleDrops = new[] { new RippleDrop(width / 2.0, height / 2.0, 0.0, 1.0) };
            var rippleMedium = new RippleMedium
            {
                WaveSpeed = Math.Max(1.0, maxRadius), // front reaches the corner by t=1 (we feed t as seconds)
                Wavelength = Math.Max(8.0, width / 6.0),
                SpatialDamping = 0.003,
                TimeDamping = 0.0,                    // Ripple() fades the wave in and out itself
                Strength = Math.Max(4.0, width / 80.0),
                Threshold = 0.001
            };

            for (int i = 0; i < frames; i++)
            {
                double t = frames == 1 ? 1.0 : (double)i / (frames - 1);

                // Running frames: outgoing clip's tail and incoming clip's head both advance.
                using var fromFrame = Normalize(fromClip[fromClip.Count - frames + i], width, height);
                using var toFrame = Normalize(toClip[i], width, height);

                MagickImage frame = RenderFrame(transitionType, fromFrame, toFrame, t, width, height,
                    dissolveThresholds, maxRadius, rippleDrops, rippleMedium);

                frame.AnimationDelay = (uint)delayCs;
                frame.AnimationTicksPerSecond = 100;
                frame.GifDisposeMethod = GifDisposeMethod.Background;
                yield return frame;
            }
        }

        // ---- per-frame renderers -------------------------------------------------------------

        private static MagickImage RenderFrame(
            TransitionType type, MagickImage from, MagickImage to, double t, int w, int h,
            byte[] dissolveThresholds, double maxRadius, RippleDrop[] rippleDrops, RippleMedium rippleMedium)
        {
            switch (type)
            {
                case TransitionType.Fade:
                    return Blend(from, to, t);
                case TransitionType.CrossFade:
                    return Blend(from, to, EaseInOutCubic(t));

                case TransitionType.SlideLeft:
                    return Slide(from, to, t, w, h, -t * w, 0, (1 - t) * w, 0);
                case TransitionType.SlideRight:
                    return Slide(from, to, t, w, h, t * w, 0, -(1 - t) * w, 0);
                case TransitionType.SlideUp:
                    return Slide(from, to, t, w, h, 0, -t * h, 0, (1 - t) * h);
                case TransitionType.SlideDown:
                    return Slide(from, to, t, w, h, 0, t * h, 0, -(1 - t) * h);

                case TransitionType.ZoomIn:
                    return Zoom(from, to, t, w, h, true);
                case TransitionType.ZoomOut:
                    return Zoom(from, to, t, w, h, false);

                case TransitionType.Dissolve:
                {
                    int cutoff = (int)Math.Round(t * 255.0);
                    return Reveal(from, to, w, h, (x, y) => dissolveThresholds[y * w + x] <= cutoff);
                }

                case TransitionType.IrisOpen:
                {
                    double r = t * maxRadius;
                    double cx = w / 2.0, cy = h / 2.0;
                    return Reveal(from, to, w, h, (x, y) => Dist(x, y, cx, cy) <= r); // B inside the expanding circle
                }
                case TransitionType.IrisClose:
                {
                    double r = (1 - t) * maxRadius;
                    double cx = w / 2.0, cy = h / 2.0;
                    return Reveal(to, from, w, h, (x, y) => t < 1 && Dist(x, y, cx, cy) <= r); // A inside the shrinking circle, B outside
                }

                case TransitionType.WipeLeft:
                {
                    double edge = t * w;
                    return Reveal(from, to, w, h, (x, y) => x <= edge); // B sweeps in from the left
                }
                case TransitionType.WipeRight:
                {
                    double edge = (1 - t) * w;
                    return Reveal(from, to, w, h, (x, y) => x >= edge); // B sweeps in from the right
                }
                case TransitionType.WipeDiagonal:
                {
                    return Reveal(from, to, w, h, (x, y) => ((double)x / w + (double)y / h) * 0.5 <= t);
                }

                case TransitionType.DipToBlack:
                    return DipToBlack(from, to, t, w, h);
                case TransitionType.BlurDissolve:
                    return BlurDissolve(from, to, t, w, h);
                case TransitionType.Ripple:
                    return Ripple(from, to, t, rippleDrops, rippleMedium);

                default:
                    return Blend(from, to, t);
            }
        }

        // Cross-dissolve: a true interpolation from A (amount 0) to B (amount 1), alpha included.
        private static MagickImage Blend(MagickImage from, MagickImage to, double amount)
        {
            var frame = (MagickImage)from.Clone();
            frame.Alpha(AlphaAction.Set);
            frame.Composite(to, CompositeOperator.Blend, (amount * 100.0).ToString(CultureInfo.InvariantCulture));
            return frame;
        }

        private static MagickImage Slide(MagickImage from, MagickImage to, double t, int w, int h,
            double fromX, double fromY, double toX, double toY)
        {
            var frame = new MagickImage(MagickColors.Transparent, (uint)w, (uint)h);
            frame.Composite(from, (int)Math.Round(fromX), (int)Math.Round(fromY), CompositeOperator.Over);
            frame.Composite(to, (int)Math.Round(toX), (int)Math.Round(toY), CompositeOperator.Over);
            return frame;
        }

        private static MagickImage Zoom(MagickImage from, MagickImage to, double t, int w, int h, bool zoomIn)
        {
            // Zoom in: the outgoing clip grows from 1x to 2x. Zoom out: the incoming clip settles from 2x to 1x.
            double scale = zoomIn ? (1.0 + t) : (2.0 - t);
            using var scaled = (MagickImage)(zoomIn ? from : to).Clone();
            scaled.Resize(new MagickGeometry((uint)Math.Max(1, w * scale), (uint)Math.Max(1, h * scale)) { IgnoreAspectRatio = true });

            using var zoomed = Normalize(scaled, w, h); // centred, cropped to the canvas
            return zoomIn ? Blend(zoomed, to, t) : Blend(from, zoomed, t);
        }

        // Takes each pixel (alpha included) from `overlay` where predicate(x,y) is true, else from `baseFrame`.
        private static MagickImage Reveal(MagickImage baseFrame, MagickImage overlay, int w, int h, Func<int, int, bool> revealed)
        {
            byte[] output = ReadRgba(baseFrame);
            byte[] source = ReadRgba(overlay);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (revealed(x, y))
                    {
                        int index = (y * w + x) * 4;
                        Buffer.BlockCopy(source, index, output, index, 4);
                    }
                }
            }

            var frame = new MagickImage();
            frame.ReadPixels(output, new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "RGBA"));
            return frame;
        }

        private static byte[] ReadRgba(MagickImage image)
        {
            using var pixels = image.GetPixels();
            return pixels.ToByteArray("RGBA");
        }

        private static MagickImage DipToBlack(MagickImage from, MagickImage to, double t, int w, int h)
        {
            using var black = new MagickImage(MagickColors.Black, (uint)w, (uint)h);
            return t < 0.5
                ? Blend(from, black, t / 0.5)          // fade A out to black
                : Blend(black, to, (t - 0.5) / 0.5);   // fade B in from black
        }

        private static MagickImage BlurDissolve(MagickImage from, MagickImage to, double t, int w, int h)
        {
            double maxSigma = Math.Max(2.0, Math.Min(w, h) / 60.0);
            using var fromBlur = (MagickImage)from.Clone();
            fromBlur.Blur(0, t * maxSigma);          // A gets blurrier as it leaves
            using var toBlur = (MagickImage)to.Clone();
            toBlur.Blur(0, (1.0 - t) * maxSigma);    // B starts blurred and sharpens in
            return Blend(fromBlur, toBlur, t);
        }

        private static MagickImage Ripple(MagickImage from, MagickImage to, double t,
            RippleDrop[] drops, RippleMedium medium)
        {
            using var blended = Blend(from, to, EaseInOutCubic(t));
            // Feed t directly as the wave's elapsed seconds; the medium is tuned so the front crosses the
            // frame by t=1. The strength peaks mid-transition and is zero at both ends, so neither clip jumps.
            medium.Strength *= Math.Sin(Math.PI * t);
            return RippleRenderer.RenderFrame(blended, t, drops, medium);
        }

        // Returns a copy of `source` centred on a targetWidth x targetHeight canvas, keeping its timing.
        internal static MagickImage Normalize(IMagickImage<byte> source, int targetWidth, int targetHeight)
        {
            if ((int)source.Width == targetWidth && (int)source.Height == targetHeight)
                return (MagickImage)source.Clone();

            var canvas = new MagickImage(MagickColors.Transparent, (uint)targetWidth, (uint)targetHeight)
            {
                AnimationDelay = source.AnimationDelay,
                AnimationTicksPerSecond = source.AnimationTicksPerSecond,
                GifDisposeMethod = source.GifDisposeMethod
            };
            int x = (targetWidth - (int)source.Width) / 2;
            int y = (targetHeight - (int)source.Height) / 2;
            canvas.Composite(source, x, y, CompositeOperator.Over);
            return canvas;
        }

        private static double Dist(int x, int y, double cx, double cy)
        {
            double dx = x - cx, dy = y - cy;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double EaseInOutCubic(double t)
        {
            return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        }
    }
}
