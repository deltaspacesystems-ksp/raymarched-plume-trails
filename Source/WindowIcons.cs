using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The icons in the title bar of the settings window (minimise, maximise, restore, close): small smooth textures, a light glyph with a faint dark edge, so that they
    // read on the dark default button and on a light one. Drawn once, at the size they are shown (no scaling in the window).
    internal static class WindowIcons
    {
        public static Texture2D Minimize, Maximize, Restore, Close;
        private const int N = 14;
        private const int Sub = 4;      // sub-samples per pixel side: the diagonals of the cross are smooth

        public static void Ensure()
        {
            if (Minimize != null) return;
            Minimize = Make(0); Maximize = Make(1); Restore = Make(2); Close = Make(3);
        }

        private static bool Box(float x, float y, float x0, float y0, float x1, float y1) { return x >= x0 && x < x1 && y >= y0 && y < y1; }

        // is the point part of the glyph? Pixel units, y = 0 is the bottom row; strokes are 1.6 px thick
        private static bool Glyph(int kind, float x, float y)
        {
            switch (kind)
            {
                case 0: return Box(x, y, 2.5f, 3.2f, 11.5f, 4.8f);                                                         // a bar
                case 1: return Box(x, y, 2.5f, 2.5f, 11.5f, 11.5f) && !Box(x, y, 4.1f, 4.1f, 9.9f, 9.9f);                  // a frame
                case 2:
                {
                    bool front = Box(x, y, 2.5f, 2.5f, 9.5f, 9.5f) && !Box(x, y, 4.1f, 4.1f, 7.9f, 7.9f);                 // two frames, the front one over the back one
                    bool back = Box(x, y, 4.5f, 4.5f, 11.5f, 11.5f) && !Box(x, y, 6.1f, 6.1f, 9.9f, 9.9f) && !Box(x, y, 2.5f, 2.5f, 9.5f, 9.5f);
                    return front || back;
                }
                default: return Box(x, y, 2.5f, 2.5f, 11.5f, 11.5f) && (Mathf.Abs(x - y) <= 1.15f || Mathf.Abs(x + y - (N - 0f)) <= 1.15f);   // a cross
            }
        }

        // how much of the pixel (x, y) the glyph covers
        private static float Coverage(int kind, int x, int y)
        {
            int hit = 0;
            for (int j = 0; j < Sub; j++)
                for (int i = 0; i < Sub; i++)
                    if (Glyph(kind, x + (i + 0.5f) / Sub, y + (j + 0.5f) / Sub)) hit++;
            return hit / (float)(Sub * Sub);
        }

        private static Texture2D Make(int kind)
        {
            float[] cov = new float[N * N];
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) cov[y * N + x] = Coverage(kind, x, y);
            Color[] px = new Color[N * N];
            for (int y = 0; y < N; y++)
            {
                for (int x = 0; x < N; x++)
                {
                    float c = cov[y * N + x], edge = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < N && ny < N) edge = Mathf.Max(edge, cov[ny * N + nx]);
                        }
                    float shade = (1f - c) * 0.45f * edge;           // the faint dark edge, only outside the glyph
                    float a = c + shade;
                    px[y * N + x] = a <= 0f ? new Color(0f, 0f, 0f, 0f) : new Color(0.96f * c / a, 0.96f * c / a, 0.96f * c / a, a);
                }
            }
            Texture2D t = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels(px);
            t.Apply();
            return t;
        }
    }
}
