using System;
using ImageMagick;

namespace GifProcessorApp
{
    // Raw RGBA buffers (8 bits per channel, 4 bytes per pixel) shared by the per-pixel effect renderers.
    // All mixing is alpha-weighted: a transparent pixel carries a meaningless colour (usually black) that
    // must not bleed into its neighbours. The all-opaque case has a fast path.
    internal static class RgbaPixels
    {
        public static byte[] Read(IMagickImage<byte> image)
        {
            using var pixels = image.GetPixels();
            return pixels.ToByteArray("RGBA")!; // never null for a valid frame
        }

        // Caller owns the result.
        public static MagickImage ToImage(byte[] rgba, uint width, uint height)
        {
            var image = new MagickImage();
            image.ReadPixels(rgba, new PixelReadSettings(width, height, StorageType.Char, "RGBA"));
            image.ResetPage(); // uniform full-canvas page so the collection stays Optimize-able
            return image;
        }

        // Bilinear sample of `src` at (sx, sy) into dst[di..di+3]. Out-of-range positions use the nearest
        // edge pixel rather than punching a transparent hole.
        public static void SampleBilinear(byte[] src, int w, int h, double sx, double sy, byte[] dst, int di)
        {
            sx = Math.Clamp(sx, 0.0, w - 1);
            sy = Math.Clamp(sy, 0.0, h - 1);

            int x0 = (int)sx;
            int y0 = (int)sy;
            int x1 = Math.Min(x0 + 1, w - 1);
            int y1 = Math.Min(y0 + 1, h - 1);

            double fx = sx - x0;
            double fy = sy - y0;
            double w00 = (1.0 - fx) * (1.0 - fy);
            double w10 = fx * (1.0 - fy);
            double w01 = (1.0 - fx) * fy;
            double w11 = fx * fy;

            int i00 = (y0 * w + x0) * 4;
            int i10 = (y0 * w + x1) * 4;
            int i01 = (y1 * w + x0) * 4;
            int i11 = (y1 * w + x1) * 4;

            double scale = 1.0;
            byte alpha = 255;
            if ((src[i00 + 3] & src[i10 + 3] & src[i01 + 3] & src[i11 + 3]) != 255)
            {
                w00 *= src[i00 + 3];
                w10 *= src[i10 + 3];
                w01 *= src[i01 + 3];
                w11 *= src[i11 + 3];
                double sum = w00 + w10 + w01 + w11;
                alpha = ToByte(sum);
                scale = sum > 0.0 ? 1.0 / sum : 0.0;
            }

            for (int c = 0; c < 3; c++)
            {
                dst[di + c] = ToByte((src[i00 + c] * w00 + src[i10 + c] * w10
                                    + src[i01 + c] * w01 + src[i11 + c] * w11) * scale);
            }
            dst[di + 3] = alpha;
        }

        // Cross-dissolve: a[ai] at coverage 0, b[bi] at coverage 1. dst may be a or b.
        public static void Dissolve(byte[] a, int ai, byte[] b, int bi, double coverage, byte[] dst, int di)
        {
            double wa = 1.0 - coverage;
            double wb = coverage;
            double scale = 1.0;
            byte alpha = 255;
            if ((a[ai + 3] & b[bi + 3]) != 255)
            {
                wa *= a[ai + 3];
                wb *= b[bi + 3];
                double sum = wa + wb;
                alpha = ToByte(sum);
                scale = sum > 0.0 ? 1.0 / sum : 0.0;
            }

            for (int c = 0; c < 3; c++)
            {
                dst[di + c] = ToByte((a[ai + c] * wa + b[bi + c] * wb) * scale);
            }
            dst[di + 3] = alpha;
        }

        // Paints a colour over a pixel (source-over) at the given opacity.
        public static void PaintOver(byte[] buf, int i, double opacity, int r, int g, int b)
        {
            if (opacity <= 0.0) return;
            double wColor = Math.Min(opacity, 1.0);
            double wPixel = (1.0 - wColor) * buf[i + 3] / 255.0;
            double sum = wColor + wPixel;
            buf[i] = ToByte((buf[i] * wPixel + r * wColor) / sum);
            buf[i + 1] = ToByte((buf[i + 1] * wPixel + g * wColor) / sum);
            buf[i + 2] = ToByte((buf[i + 2] * wPixel + b * wColor) / sum);
            buf[i + 3] = ToByte(sum * 255.0);
        }

        private static byte ToByte(double value) => (byte)Math.Clamp((int)(value + 0.5), 0, 255);
    }
}
