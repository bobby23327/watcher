using Godot;

internal static class SeepageBake
{
    private const float CatchmentReachM = 6, HeightForShelterM = 8, DryOffshoreM = 15;
    private static readonly Vector2[] Neighbours =
        [Vector2.Right, Vector2.Left, Vector2.Up, Vector2.Down, new(0.707f, 0.707f),
         new(-0.707f, 0.707f), new(0.707f, -0.707f), new(-0.707f, -0.707f)];

    internal static Image Measure(HabitatGrid grid, HabitatClimate climate, HabitatBakePlan plan)
    {
        var field = Image.CreateEmpty(HabitatGrid.Side, HabitatGrid.Side, false, Image.Format.Rgb8);
        using var moisture = new FastNoiseLite { Seed = plan.Seed, Frequency = 0.105f, FractalOctaves = 3 };
        for (int i = 0; i < HabitatGrid.Side * HabitatGrid.Side; i++)
        {
            var site = HabitatGrid.Point(i);
            var weather = climate.Surface(site);
            float land = 1 - Mathf.SmoothStep(4, DryOffshoreM, grid.Distance(site));
            var cover = Potential(grid, site, weather, 0.5f + 0.5f * moisture.GetNoise2Dv(site));
            field.SetPixel(i % HabitatGrid.Side, i / HabitatGrid.Side, new(cover.X * land, cover.Y * land, cover.Z * land));
        }
        return field;
    }

    private static Vector3 Potential(HabitatGrid grid, Vector2 site, Color weather, float patch)
    {
        float runoff = 0, shaded = 0, height = grid.Height(site);
        foreach (var direction in Neighbours)
        {
            float rise = grid.Height(site + direction * CatchmentReachM) - height;
            float bank = Mathf.SmoothStep(0.1f, HeightForShelterM, rise);
            runoff += bank / Neighbours.Length;
            // At this latitude a southern horizon intercepts the midday sun.
            shaded = Mathf.Max(shaded, bank * Mathf.Max(0, direction.Y));
        }
        float lee = 1 - weather.G;
        float cushion = Mathf.Clamp(0.12f + 0.32f * lee + 0.24f * shaded + 0.38f * patch, 0, 1);
        float seep = Mathf.Clamp(0.10f + 0.95f * runoff + 0.24f * grid.Cavity(site) + 0.26f * patch, 0, 1);
        float spray = Mathf.Clamp(0.16f + 0.54f * weather.R + 0.25f * patch, 0, 1);
        return new(cushion, seep, spray);
    }
}
