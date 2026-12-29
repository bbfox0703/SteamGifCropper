using System;
using System.Collections.Generic;
using System.Linq;

namespace GifProcessorApp
{
    // Which A->B morph to run during the transition window.
    public enum MorphStyle
    {
        RaindropReveal = 0, // raindrops fall on A; their spreading puddles cross-dissolve to B
        TileFlip = 1,       // the canvas is split into cells that flip A->B one by one
        Spotlight = 2,      // a bouncing searchlight reveals B, then expands to fill the frame
        Jigsaw = 3,         // puzzle pieces fill in A->B one by one, with fading boundary lines
        Brick = 4,          // planks of B drop in and stack over A with an impact bounce
        WaterFill = 5,      // water rises over A; below the surface (refracted, with bubbles) shows B
    }

    // Tile-flip squash axis / sense. Up/Down squash vertically, Left/Right horizontally; Random picks a
    // per-cell axis. Enum order matches the dialog's direction dropdown index.
    public enum TileFlipDirection
    {
        Random = 0,
        Up = 1,
        Down = 2,
        Left = 3,
        Right = 4,
    }

    // Parameters for the A->B "morph" transition (its own timeline, distinct from the concat overlap
    // model): A plays for PreRollSeconds, then A morphs into B over MorphSeconds (A is fully gone by the
    // end and its leftover is discarded), then B's remaining footage plays to the end. Output is a single
    // full-width 766px GIF (no auto-split), chainable. BuildSettings() does the control->settings mapping.
    public class MorphSettings
    {
        public string InputAPath { get; set; }
        public string InputBPath { get; set; }
        public string OutputPath { get; set; }

        public MorphStyle Style { get; set; } = MorphStyle.RaindropReveal;
        public double PreRollSeconds { get; set; } = 2.0;   // A alone before the morph
        public double MorphSeconds { get; set; } = 3.0;     // length of the A->B morph window
        public int Fps { get; set; } = 20;                  // morph-window frame rate (A/B resampled to it)
        public bool KeepOriginalSize { get; set; } = false; // true: use A's size; false: fit to 766px
        public int Seed { get; set; } = 20240601;

        // Raindrop-reveal style.
        public double RainIntensity { get; set; } = 30.0;        // number of drops over the window
        public double DropSizeVariationPct { get; set; } = 40.0; // +/- variation of each drop's max radius
        public double SpreadRadius { get; set; } = 90.0;         // px: base max puddle radius
        public double SoftEdge { get; set; } = 8.0;              // px feather of the puddle edge

        // Tile-flip style (Divisions is also reused by the jigsaw style for the piece count).
        public int Divisions { get; set; } = 8;                                       // cells across the width
        public TileFlipDirection FlipDirection { get; set; } = TileFlipDirection.Random;

        // Spotlight style.
        public double SpotlightRadius { get; set; } = 120.0;       // px: circle radius while moving
        public double SpotlightSpeed { get; set; } = 400.0;        // px/sec travel speed
        public double SpotlightExpandSeconds { get; set; } = 1.0;  // final expand duration (must be > 0 to reach full B)
        public double SpotlightSoftEdge { get; set; } = 6.0;       // px feather

        // Jigsaw style (uses Divisions for the piece count across the width).
        public bool JigsawShowLines { get; set; } = true;          // draw piece-boundary lines while assembling
        public int JigsawLineR { get; set; } = 255;                // boundary line colour (RGB 0..255)
        public int JigsawLineG { get; set; } = 255;
        public int JigsawLineB { get; set; } = 255;

        public SpotlightParams ToSpotlightParams()
        {
            return new SpotlightParams
            {
                Radius = SpotlightRadius,
                Speed = SpotlightSpeed,
                ExpandSeconds = SpotlightExpandSeconds,
                Soft = SpotlightSoftEdge,
                Seed = Seed,
            };
        }

        // Brick (plank-drop) style. The overall pace is the shared MorphSeconds; these physics inputs shape
        // the fall acceleration and the impact bounce (height + g -> impact velocity -> bounce size;
        // hardness -> bounce amount; weight -> settle rate).
        public int BrickPieces { get; set; } = 10;                                  // planks along the fall axis
        public BrickDirection BrickDirection { get; set; } = BrickDirection.Down;
        public double BrickTotalHeightM { get; set; } = 5.0;                         // canvas height in metres
        public double BrickGravity { get; set; } = 9.8;                             // g (m/s^2)
        public double BrickWeight { get; set; } = 1.0;                              // heavier -> settles faster
        public double BrickHardness { get; set; } = 50.0;                           // 0..100 (%) -> bounce amount

        public BrickParams ToBrickParams()
        {
            return new BrickParams
            {
                Pieces = BrickPieces,
                Direction = BrickDirection,
                TotalHeightM = BrickTotalHeightM,
                Gravity = BrickGravity,
                Weight = BrickWeight,
                Hardness = BrickHardness / 100.0,
            };
        }

        // Water-fill style (the fill rises over the morph window; below the surface shows B refracted with
        // rising bubbles, above shows A).
        public WaterDirection WaterDirection { get; set; } = WaterDirection.Up;
        public double WaterRefraction { get; set; } = 4.0;
        public double WaterWobble { get; set; } = 6.0;
        public double WaterBubbleSize { get; set; } = 12.0;
        public int WaterLayers { get; set; } = 3;
        // Bubble rim/highlight colour (RGB 0..255); default white preserves the original glassy look.
        public int WaterBubbleColorR { get; set; } = 255;
        public int WaterBubbleColorG { get; set; } = 255;
        public int WaterBubbleColorB { get; set; } = 255;

        public WaterParams ToWaterParams()
        {
            return new WaterParams
            {
                Direction = WaterDirection,
                RefractionStrength = WaterRefraction,
                SurfaceWobble = WaterWobble,
                BubbleSize = WaterBubbleSize,
                Layers = Math.Max(1, WaterLayers),
                Seed = Seed,
                BubbleR = WaterBubbleColorR,
                BubbleG = WaterBubbleColorG,
                BubbleB = WaterBubbleColorB,
            };
        }
    }

    // One output frame of the morph. A frame with both indices is part of the morph window, at Progress
    // (0..1) and ElapsedSeconds into it; otherwise it is a plain copy of the one clip it names.
    public readonly record struct MorphFrame(int IndexA, int IndexB, int DelayCs, double Progress = 0.0, double ElapsedSeconds = 0.0)
    {
        public const int None = -1;
    }

    // Pure timeline math for the morph: A alone for the pre-roll (its last frame is held if A is shorter),
    // the morph window, then the rest of B. Total length = pre-roll + B's length. A still image as B is
    // held for the morph plus StillHoldSeconds.
    public static class MorphTimeline
    {
        private const double StillHoldSeconds = 1.0;

        public static List<MorphFrame> Build(IReadOnlyList<int> aDelaysCs, IReadOnlyList<int> bDelaysCs,
            double preRollSeconds, double morphSeconds, int fps)
        {
            fps = GifTiming.ClampFps(fps);
            int preRoll = ToCs(preRollSeconds);
            int morph = ToCs(morphSeconds);
            if (bDelaysCs.Count == 1)
            {
                bDelaysCs = new[] { Math.Max(bDelaysCs[0], morph + ToCs(StillHoldSeconds)) };
            }
            morph = (int)Math.Min(morph, bDelaysCs.Sum(d => (long)d)); // no point morphing past the end of B

            var frames = new List<MorphFrame>();

            // Appends the part of a source frame that falls inside a phase. A sliver too short to be played
            // at its real delay is given to the frame before it.
            void AddPart(MorphFrame frame, int fullDelay)
            {
                if (frames.Count > 0 && frame.DelayCs < fullDelay && frame.DelayCs < GifTiming.MinDelayCs)
                    ExtendLast(frame.DelayCs);
                else
                    frames.Add(frame);
            }

            void ExtendLast(int cs) => frames[^1] = frames[^1] with { DelayCs = frames[^1].DelayCs + cs };

            int elapsed = 0;
            for (int i = 0; i < aDelaysCs.Count && elapsed < preRoll; i++)
            {
                int delay = Math.Min(aDelaysCs[i], preRoll - elapsed);
                AddPart(new MorphFrame(i, MorphFrame.None, delay), aDelaysCs[i]);
                elapsed += delay;
            }
            if (elapsed < preRoll) ExtendLast(preRoll - elapsed);

            int n = Math.Max(1, (int)Math.Round(morph * fps / 100.0));
            elapsed = 0;
            for (int k = 0; k < n; k++)
            {
                int delay = GifTiming.FrameDelayCs(k, fps);
                frames.Add(new MorphFrame(
                    GifTiming.FrameIndexAt(aDelaysCs, (long)preRoll + elapsed, loop: false),
                    GifTiming.FrameIndexAt(bDelaysCs, elapsed, loop: false),
                    delay, n == 1 ? 1.0 : (double)k / (n - 1), elapsed / 100.0));
                elapsed += delay;
            }

            // B continues from exactly where the morph left it, possibly in the middle of a frame.
            int morphEnd = elapsed;
            int end = 0;
            for (int i = 0; i < bDelaysCs.Count; i++)
            {
                int start = end;
                end += bDelaysCs[i];
                if (end <= morphEnd) continue;
                AddPart(new MorphFrame(MorphFrame.None, i, end - Math.Max(start, morphEnd)), bDelaysCs[i]);
            }
            return frames;
        }

        private static int ToCs(double seconds) => (int)Math.Round(Math.Max(0.0, seconds) * 100.0);
    }
}
