using Tetra3Sharp;

namespace QuickStart;

/// <summary>Renders the database's stars around a pointing into an 8-bit frame (Gaussian stars, sky and noise).</summary>
internal static class SyntheticFrame
{
    public static byte[] Render(SolverDatabase db, double raDeg, double decDeg, double fovDeg, int width, int height)
    {
        CameraModel cam = CameraModel.FromFov(fovDeg * Math.PI / 180.0, (uint)width, (uint)height);
        double ra0 = raDeg * Math.PI / 180.0, dec0 = decDeg * Math.PI / 180.0;
        var image = new double[width * height];
        const double sigma = 1.4;
        for (int i = 0; i < db.NumStars; i++)
        {
            CatalogStar s = db.GetStar(i);
            if (!Astrometry.TanProject(s.RaRad, s.DecRad, ra0, dec0, out double xi, out double eta)) continue;
            (double x, double y) = cam.TanplaneToPixel(xi, eta);
            double col = x + ((width - 1) / 2.0), row = y + ((height - 1) / 2.0);
            if (col < -5 || row < -5 || col > width + 5 || row > height + 5) continue;
            double flux = 60000.0 * Math.Pow(10.0, -0.4 * (s.Mag - 4.0));
            double amp = flux / (2.0 * Math.PI * sigma * sigma);
            for (int r = Math.Max((int)row - 6, 0); r <= Math.Min((int)row + 6, height - 1); r++)
            {
                for (int c = Math.Max((int)col - 6, 0); c <= Math.Min((int)col + 6, width - 1); c++)
                {
                    double dx = c - col, dy = r - row;
                    image[(r * width) + c] += amp * Math.Exp(-((dx * dx) + (dy * dy)) / (2.0 * sigma * sigma));
                }
            }
        }
        var rng = new Random(12345);
        var pixels = new byte[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            double noise = Math.Sqrt(-2.0 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2.0 * Math.PI * rng.NextDouble());
            pixels[i] = (byte)Math.Clamp(Math.Round(20.0 + image[i] + (3.0 * noise)), 0.0, 255.0);
        }
        return pixels;
    }
}
