using Godot;
using System;

public partial class OceanHillWaterlineTest
{
    private const int DetailSide = 33;
    private const float DetailSpacing = 0.5f;

    private void CheckShortWaveSlopes(Vector2 peak, Vector2 valley)
    {
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        using var detail = (SeaWaveProfile)sea.WaveProfile.Duplicate();
        detail.SwellContribution = detail.WindSeaContribution = 0f;
        sea.WaveProfile = detail;
        Root.AddChild(sea);
        sea.SetProcess(false);
        try
        {
            sea.EnableVoyage();
            sea.SetAirVelocity(new(18f, 0f));
            sea._Process(24f);
            sea.RestoreVoyageWaveTime(ClockSeconds);
            sea.SetHillStrengthPreview(1f);
            CheckShortWavePatch(sea, peak, "crest");
            CheckShortWavePatch(sea, valley, "basin");
        }
        finally { sea.Free(); }
    }

    private static void CheckShortWavePatch(Ocean sea, Vector2 center, string label)
    {
        sea.CenterVoyageGridAt(center);
        var full = SampleDetailPatch(sea, center, OceanHillView.Full);
        var macro = SampleDetailPatch(sea, center, OceanHillView.MacroOnly);
        var waves = SampleDetailPatch(sea, center, OceanHillView.WavesOnly);
        for (int i = 0; i < full.Length; i++) full[i] -= macro[i];
        float reference = SlopeRms(waves);
        float retained = SlopeRms(full) / reference;
        GD.Print($"Short-band {label} at {center}: slope RMS ratio {retained:F4}; reference {reference:F5}.");
        if (reference <= 0.005f || !float.IsFinite(retained) || retained < 0.90f)
            throw new InvalidOperationException($"The {label} lost its short waves on the composed sea surface.");
    }

    private static float[] SampleDetailPatch(Ocean sea, Vector2 center, OceanHillView view)
    {
        var config = (OceanHillConfig)sea.HillConfig.Duplicate();
        config.ViewMode = view;
        sea.ApplyHillConfig(config);
        var heights = new float[DetailSide * DetailSide];
        for (int z = 0; z < DetailSide; z++)
        for (int x = 0; x < DetailSide; x++)
        {
            var offset = new Vector2(x - DetailSide / 2, z - DetailSide / 2) * DetailSpacing;
            heights[x + z * DetailSide] = sea.SampleRenderedHeight(center + offset);
        }
        return heights;
    }

    private static float SlopeRms(float[] heights)
    {
        float total = 0f;
        for (int z = 0; z < DetailSide - 1; z++)
        for (int x = 0; x < DetailSide - 1; x++)
        {
            int p = x + z * DetailSide;
            var delta = new Vector2(heights[p + 1] - heights[p], heights[p + DetailSide] - heights[p]);
            total += delta.LengthSquared();
        }
        return Mathf.Sqrt(total) / ((DetailSide - 1) * DetailSpacing);
    }
}
