using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int PatchShotCount = 19;
    private const int PatchShotStride = 6;

    private async Task CapturePatches()
    {
        var field = ReadField(true);
        var focus = StrongestPatch(field);
        var shots = new List<object>();
        for (int i = 0; i < PatchShotCount; i++)
        {
            var camera = focus + new Vector2(0.08f * i, -2.8f);
            Pose(camera, 7.4f, 70f, 180f - i * 0.24f);
            if (i > 0) await Advance(PatchShotStride);
            using var beauty = await Picture($"water-{i:D2}");
            shots.Add(new { frame = i, clock = _sea.VoyageWaveSeconds, camera = _eye.GetCameraTransform().ToString() });
            if (i == 0) await CaptureDensePatch();
        }
        await CheckPatchRebase();
        WriteJson("patches", new { focus = focus.ToString(), shots });
    }

    private static Vector2 StrongestPatch(Field field)
    {
        const int stride = 4;
        int bestX = 0, bestY = 0;
        float best = 0;
        for (int y = field.Side / 4; y < 3 * field.Side / 4; y += stride)
        for (int x = field.Side / 4; x < 3 * field.Side / 4; x += stride)
        {
            float mass = 0f;
            for (int dy = -3 * stride; dy <= 3 * stride; dy += stride)
            for (int dx = -3 * stride; dx <= 3 * stride; dx += stride)
                mass += field.Film[(y + dy) * field.Side + x + dx];
            if (mass <= best) continue;
            (best, bestX, bestY) = (mass, x, y);
        }
        Require(best > 0f, "The overhead view requires naturally retained foam.");
        return new Vector2(field.Domain.X, field.Domain.Y)
            + new Vector2(bestX + 0.5f - field.Side / 2, bestY + 0.5f - field.Side / 2) * field.Cell;
    }

    private async Task CaptureDensePatch()
    {
        using var mask = CoverageProbe(true);
        _sea.MaterialOverride = mask;
        using var natural = await Picture("natural-film");
        // An equal concentration over the whole frame exposes repeat distance independently of FFT birth.
        using var dense = ConstantField(new Color(1f, 0f, 0f, 0.60f));
        var fine = _water.GetShaderParameter(NearHistoryUniform);
        var coarse = _water.GetShaderParameter(HistoryUniform);
        foreach (var material in new[] { mask, _water })
        {
            material.SetShaderParameter(NearHistoryUniform, dense);
            material.SetShaderParameter(HistoryUniform, dense);
        }
        using var denseMask = await Picture("equal-film");
        _sea.MaterialOverride = _water;
        using var denseWater = await Picture("equal-water");
        _water.SetShaderParameter(NearHistoryUniform, fine);
        _water.SetShaderParameter(HistoryUniform, coarse);
    }

    private async Task CheckPatchRebase()
    {
        using var mask = CoverageProbe(true);
        _sea.MaterialOverride = mask;
        using var before = await Picture("film-before-rebase");
        _sea.MaterialOverride = _water;
        _origin = new(1024f, -512f);
        var offset = new Vector3(_origin.X, 0f, _origin.Y);
        _station.Position -= offset;
        _eye.Position -= offset;
        _eye.ResetPhysicsInterpolation();
        _sea.SetVoyageOrigin(_origin);
        _sea._Process(0);
        using var shifted = CoverageProbe(true);
        _sea.MaterialOverride = shifted;
        using var after = await Picture("film-after-rebase");
        _sea.MaterialOverride = _water;
        var error = PixelDifference(before, after);
        Require(error.rgb_mean_codes < 0.10, $"Frozen film moved across the chart rebase: {error}.");
        WriteJson("patch-rebase", error);
    }
}
