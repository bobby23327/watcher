using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreBackwashDrainTest : AsyncSceneTest
{
    private static readonly Vector2 Beach = new(-1, -1), Isolated = new(-1, 7), Offshore = new(15, -1);

    protected override Task RunTest()
    {
        var bed = FlatShore();
        using var field = new ShoreBackwashField(bed);
        Require(field.SamplingSites > 0 && field.SamplingSites < 16 * 16, "The inlet must sample only its shallow shore band.");
        float atThirty = Recede(field, 30);
        field.Reset();
        float atSixty = Recede(field, 60);
        Require(Mathf.Abs(atThirty - atSixty) < 0.15f, "Drainage changed materially with display rate.");
        field.Advance(0, true, _ => true, (_, _) => -1);
        Require(field.ResolveHeight(Beach, -1) == -1, "Seeking into a dry trough retained a future wave.");
        GD.Print($"Open shore one second after a 1.5 m crest: {atThirty:F3} m at 30 Hz, {atSixty:F3} m at 60 Hz.");
        Quit();
        return Task.CompletedTask;
    }

    private static float Recede(ShoreBackwashField field, int fps)
    {
        float held = 0;
        for (int i = 0; i <= 16 * fps; i++)
        {
            float t = (float)i / fps;
            float incoming = t < 1 ? 1.5f : Mathf.Max(-1, 1.5f - 2.5f * (t - 1));
            int coastQueries = 0;
            field.Advance(t, true, site =>
            {
                System.Threading.Interlocked.Increment(ref coastQueries);
                return field.SamplingPosition(site).Y < 3;
            }, (_, _) => incoming);
            int sliceLimit = Mathf.CeilToInt(field.SamplingSites / (fps * ShoreBackwashField.SampleSeconds)) + 2;
            Require(coastQueries <= sliceLimit, "A display frame resampled the whole shoreline.");
            float water = field.ResolveHeight(Beach, incoming);
            Require(water >= incoming && water <= 1.501f, "The shore lost the crest or created a taller one.");
            Require(field.ResolveHeight(Isolated, incoming) == incoming, "An isolated cell received open-shore water.");
            Require(field.ResolveHeight(Offshore, incoming) == incoming, "Retention reached the open sea.");
            if (i == 2 * fps) held = water;
        }
        Require(held > 0.25f && held < 1.5f, "Backwash must still be draining after the offshore trough has passed.");
        Require(field.ResolveHeight(Beach, -1) == -1, "Exposed sand never drained.");
        return held;
    }

    private static CoastalBathymetry FlatShore()
    {
        const int side = 16;
        using var depth = Image.CreateEmpty(side, side, false, Image.Format.Rgbah);
        using var distance = Image.CreateEmpty(side, side, false, Image.Format.Rh);
        depth.Fill(new Color(0.04f, 0, 0, 0));
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            distance.SetPixel(x, z, new Color(x * 2f - 15f, 0, 0));
        using var grid = new CoastSurveyGrid { Size = new Vector2I(side, side), CellMeters = 2 };
        using var survey = new CoastSurveyDefinition { Grid = grid, Soundings = depth, ShoreDistance = distance };
        return new CoastalBathymetry(survey);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
