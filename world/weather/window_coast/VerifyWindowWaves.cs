using Godot;
using System;

public partial class VerifyWindowWaves : ResourceBake
{
    private const string StationSurvey = "res://world/weather/island_survey.tres";
    private static readonly Vector2 GrottoApproach = new(46, -127);
    private static readonly Vector2 HeadlandApproach = new(-103, 46);
    private const int WaveSteps = 480;
    private const float MinimumExcursionM = 0.01f;

    protected override void Bake()
    {
        var bed = new CoastalBathymetry(GD.Load<CoastSurveyDefinition>(StationSurvey));
        using var solver = new WaveParticlesSolver();
        solver.Start(Vector2.Down, bed);
        var grotto = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
        var headland = grotto;
        for (int i = 0; i < WaveSteps; i++)
        {
            solver.PrepareStep(Vector2.Right, WaveParticlesSolver.Population.Continue);
            solver.Field.PublishSnapshot();
            grotto = Extend(grotto, solver.Field.HeightAt(GrottoApproach, 1));
            headland = Extend(headland, solver.Field.HeightAt(HeadlandApproach, 1));
        }
        if (grotto.Y - grotto.X < MinimumExcursionM || headland.Y - headland.X < MinimumExcursionM)
            throw new InvalidOperationException($"Missing local shore wave at cave or headland: {grotto}, {headland}.");
        GD.Print($"WATCH local wave range: cave approach {grotto} m, headland approach {headland} m.");
        Quit();
    }

    private static Vector2 Extend(Vector2 range, float value) =>
        new(Mathf.Min(range.X, value), Mathf.Max(range.Y, value));
}
