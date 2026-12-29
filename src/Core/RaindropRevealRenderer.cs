using System.Threading.Tasks;
using ImageMagick;

namespace GifProcessorApp
{
    // Cross-dissolves clip A into clip B per the raindrop coverage mask, one morph frame at a time. Like
    // the other renderers it works on raw RGBA byte[] (Q8) + Parallel.For: out = A*(1-cov) + B*cov, where
    // cov is the soft puddle coverage from RaindropRevealField. The soft puddle edges give the "暈開"
    // spreading look without a separate blur pass.
    public static class RaindropRevealRenderer
    {
        // A and B must already be the same size. Returns a new image the size of A; the caller owns it.
        public static MagickImage RenderFrame(IMagickImage<byte> frameA, IMagickImage<byte> frameB,
            double t, RaindropSeed[] drops, double soft)
        {
            uint w = frameA.Width;
            uint h = frameA.Height;
            int iw = (int)w;
            int ih = (int)h;

            byte[] a = RgbaPixels.Read(frameA);
            byte[] b = RgbaPixels.Read(frameB);
            byte[] dst = new byte[a.Length];

            Parallel.For(0, ih, y =>
            {
                int rowBase = y * iw * 4;
                for (int x = 0; x < iw; x++)
                {
                    double cov = RaindropRevealField.Coverage(x, y, t, drops, soft);
                    int idx = rowBase + x * 4;
                    RgbaPixels.Dissolve(a, idx, b, idx, cov, dst, idx);
                }
            });

            return RgbaPixels.ToImage(dst, w, h);
        }
    }
}
