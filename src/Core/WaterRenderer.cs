using System;
using System.Threading.Tasks;
using ImageMagick;

namespace GifProcessorApp
{
    // Renders one "water fill + bubbles" frame onto a raw RGBA byte[] (Q8). Above the wavy surface the
    // output is `aboveSrc` unchanged; below it the output is `belowSrc` refracted by a gentle shimmer and,
    // where bubbles sit, magnified through them with a bright rim + highlight. The water level / surface /
    // bubble schedule come from the pure WaterField. The above/below sources are separate so the same
    // renderer serves both the single-GIF effect (above == below == the frame) and the A->B morph
    // (above == A, below == B).
    public static class WaterRenderer
    {
        // effectAlpha (0..1) fades the whole water effect toward the plain `aboveSrc` (1 = full water,
        // 0 = no effect) — used by the main-UI fade-out after the tank is full. The morph passes 1.
        public static MagickImage RenderFrame(IMagickImage<byte> aboveSrc, IMagickImage<byte> belowSrc,
            double fillFrac, double te, WaterParams p, double effectAlpha = 1.0)
        {
            uint w = aboveSrc.Width;
            uint h = aboveSrc.Height;
            int iw = (int)w;
            int ih = (int)h;

            byte[] above = RgbaPixels.Read(aboveSrc);
            byte[] below = RgbaPixels.Read(belowSrc);
            byte[] dst = new byte[above.Length];

            bool hasWater = fillFrac > 0.0 && effectAlpha > 0.0;

            // Pass 1: above the surface = aboveSrc as-is; below = belowSrc with the refraction shimmer.
            Parallel.For(0, ih, y =>
            {
                int rowBase = y * iw * 4;
                for (int x = 0; x < iw; x++)
                {
                    int idx = rowBase + x * 4;
                    if (hasWater && WaterField.IsUnderwater(x, y, te, fillFrac, iw, ih, p))
                    {
                        var (dx, dy) = WaterField.Shimmer(x, y, te, p);
                        RgbaPixels.SampleBilinear(below, iw, ih, x + dx, y + dy, dst, idx);
                    }
                    else
                    {
                        dst[idx] = above[idx];
                        dst[idx + 1] = above[idx + 1];
                        dst[idx + 2] = above[idx + 2];
                        dst[idx + 3] = above[idx + 3];
                    }
                }
            });

            // Pass 2: bubbles (sequential; far/small first so near/big draw on top).
            if (hasWater)
            {
                WaterBubble[] bubbles = WaterField.Bubbles(te, fillFrac, iw, ih, p);
                Array.Sort(bubbles, (a, b) => a.R.CompareTo(b.R));
                foreach (var b in bubbles)
                {
                    DrawBubble(dst, below, iw, ih, te, fillFrac, p, b);
                }
            }

            // Fade-out: blend the whole water result toward the plain (above) source.
            if (effectAlpha < 1.0)
            {
                double alpha = effectAlpha < 0.0 ? 0.0 : effectAlpha;
                Parallel.For(0, ih, y =>
                {
                    int rowBase = y * iw * 4;
                    for (int x = 0; x < iw; x++)
                    {
                        int idx = rowBase + x * 4;
                        RgbaPixels.Dissolve(above, idx, dst, idx, alpha, dst, idx);
                    }
                });
            }

            return RgbaPixels.ToImage(dst, w, h);
        }

        private static void DrawBubble(byte[] dst, byte[] below, int w, int h, double te,
            double fillFrac, WaterParams p, WaterBubble b)
        {
            int x0 = Math.Max(0, (int)Math.Floor(b.X - b.R - 1));
            int x1 = Math.Min(w - 1, (int)Math.Ceiling(b.X + b.R + 1));
            int y0 = Math.Max(0, (int)Math.Floor(b.Y - b.R - 1));
            int y1 = Math.Min(h - 1, (int)Math.Ceiling(b.Y + b.R + 1));
            double hx = b.X - 0.32 * b.R, hy = b.Y - 0.32 * b.R; // specular highlight centre
            double bubbleAlpha = Math.Min(1.0, b.Opacity * 1.8);  // overall visibility (fades near the surface)
            byte[] tmp = new byte[4];

            for (int py = y0; py <= y1; py++)
            {
                for (int px = x0; px <= x1; px++)
                {
                    double ddx = px - b.X, ddy = py - b.Y;
                    double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (dist > b.R) continue;
                    if (!WaterField.IsUnderwater(px, py, te, fillFrac, w, h, p)) continue;

                    int idx = (py * w + px) * 4;

                    // Lens: sample the underwater source magnified toward the bubble centre (+ shimmer),
                    // blended toward the existing underwater pixel by the bubble's visibility so a fading
                    // bubble dissolves rather than distorting at full strength.
                    double m = WaterField.LensFactor(dist, b.R, b.Lens);
                    double sx = b.X + ddx * m;
                    double sy = b.Y + ddy * m;
                    var (shx, shy) = WaterField.Shimmer(sx, sy, te, p);
                    RgbaPixels.SampleBilinear(below, w, h, sx + shx, sy + shy, tmp, 0);
                    RgbaPixels.Dissolve(dst, idx, tmp, 0, bubbleAlpha, dst, idx);

                    // Bright rim near the edge (tinted by the chosen bubble colour; default white).
                    double rim = dist / b.R;
                    if (rim > 0.82)
                    {
                        double k = (rim - 0.82) / 0.18 * b.Opacity;
                        RgbaPixels.PaintOver(dst, idx, k, p.BubbleR, p.BubbleG, p.BubbleB);
                    }

                    // Specular highlight spot.
                    double hdx = px - hx, hdy = py - hy;
                    double hd = Math.Sqrt(hdx * hdx + hdy * hdy);
                    if (hd < b.R * 0.22)
                    {
                        double k = (1.0 - hd / (b.R * 0.22)) * 0.6 * b.Opacity;
                        RgbaPixels.PaintOver(dst, idx, k, p.BubbleR, p.BubbleG, p.BubbleB);
                    }
                }
            }
        }
    }
}
