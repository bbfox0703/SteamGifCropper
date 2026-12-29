using System.Threading.Tasks;
using ImageMagick;

namespace GifProcessorApp
{
    // Applies a RippleField displacement field to an image, one frame at a time. Kept separate from the
    // Magick-heavy GifProcessor (and from the pure RippleField math) so the wave physics stays unit-tested.
    //
    // Per output pixel we look up a displaced source position (inverse mapping) and bilinearly sample it,
    // which produces the refraction/lensing look of water ripples. Done with direct RGBA byte buffers +
    // Parallel.For (no ImageMagick Drawables / Q8 Displace map), so it is fast and dodges Q8 quantization.
    public static class RippleRenderer
    {
        // Renders `source` displaced by the ripple field at absolute time t (seconds). Returns a new image
        // the same size as the source; the caller owns it.
        public static MagickImage RenderFrame(IMagickImage<byte> source, double t, RippleDrop[] drops, RippleMedium medium)
        {
            uint w = source.Width;
            uint h = source.Height;
            int iw = (int)w;
            int ih = (int)h;

            byte[] src = RgbaPixels.Read(source);
            byte[] dst = new byte[src.Length];

            Parallel.For(0, ih, y =>
            {
                int rowBase = y * iw * 4;
                for (int x = 0; x < iw; x++)
                {
                    var (dx, dy) = RippleField.Displacement(x, y, t, drops, medium);
                    RgbaPixels.SampleBilinear(src, iw, ih, x + dx, y + dy, dst, rowBase + x * 4);
                }
            });

            return RgbaPixels.ToImage(dst, w, h);
        }
    }
}
