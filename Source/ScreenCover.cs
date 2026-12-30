using System;

namespace RaymarchedPlumeTrails
{
    // HOW MUCH OF THE SCREEN THE SMOKE HIDES, on a coarse grid. Its cost is the number of pixels it is computed for: a cloud over half of a wide screen cost 40 ms at full
    // resolution, a trail in the distance next to nothing. No Unity types here: Tools/test_screen_cover.ps1 runs this code outside the game.
    internal sealed class ScreenCover
    {
        private const int Wide = 32, High = 18;
        private readonly bool[] hidden = new bool[Wide * High];
        private int count;

        public float Share { get { return count / (float)(Wide * High); } }
        public void Clear() { Array.Clear(hidden, 0, hidden.Length); count = 0; }

        // a disc on the screen, which goes from -1 to 1 both ways
        public void Disc(float x, float y, float radiusX, float radiusY)
        {
            if (count == hidden.Length || radiusX <= 0f || radiusY <= 0f) return;
            int x0 = Cell(x - radiusX, Wide), x1 = Cell(x + radiusX, Wide), y0 = Cell(y - radiusY, High), y1 = Cell(y + radiusY, High);
            for (int j = Math.Max(y0, 0); j <= Math.Min(y1, High - 1); j++)
                for (int i = Math.Max(x0, 0); i <= Math.Min(x1, Wide - 1); i++)
                {
                    if (hidden[j * Wide + i]) continue;
                    float dx = ((i + 0.5f) * 2f / Wide - 1f - x) / radiusX, dy = ((j + 0.5f) * 2f / High - 1f - y) / radiusY;
                    if (dx * dx + dy * dy > 1f) continue;
                    hidden[j * Wide + i] = true; count++;
                }
        }
        private static int Cell(float at, int cells) { return (int)Math.Floor(Math.Max(-2f, Math.Min(at, 2f)) * 0.5f * cells + 0.5f * cells); }

        // the scale of the smoke buffer at which no more than 'budget' pixels are computed; in steps of 0.05, so that the buffer is not made anew all the time
        public static float Scale(float share, float screenPixels, float budget, float least)
        {
            float scale = (float)Math.Sqrt(budget / Math.Max(share * screenPixels, 1f));
            return Math.Max(least, Math.Min(1f, (float)Math.Floor(scale * 20f + 0.001f) / 20f));
        }
    }
}
