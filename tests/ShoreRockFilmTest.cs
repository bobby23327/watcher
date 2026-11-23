using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreRockFilmTest : AsyncSceneTest
{
    private const float Step = 0.08f;
    private const int Column = 64;
    private const float StrongLaunchMps = 8.6f;
    private const float WeakLaunchMps = 3.0f;
    private const int HighMarkMeters = 3;
    private const int ToeMeters = 0;
    private readonly ShoreRockFilm _film = new();
    private readonly ShoreImpactWash _outflow = new();
    private static readonly Vector2 Contact = RockFilmVolume.Origin + Vector2.One * ((Column + 0.5f) * RockFilmVolume.CellMeters);
    private readonly Vector2[] _recededWaterline = [new(-0.75f, -0.75f)];
    private float _clock;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wet-cliff profiles require GPU texture readback.");
        Strike(StrongLaunchMps);
        await Advance(12);
        var high = MoistureAt(HighMarkMeters);
        if (high.R < 0.65f || high.G < 0.60f || MoistureAt(HighMarkMeters + 3).R > 0.01f)
            throw new InvalidOperationException("The run-up must wet the wall to its ballistic height.");
        await Advance(18);
        var receded = MoistureAt(HighMarkMeters);
        if (!(receded.G < high.G * 0.40f && receded.R > 0.48f && HasOutflow()))
            throw new InvalidOperationException("A receding sheet must leave a stain and delayed whitewater.");
        Strike(WeakLaunchMps);
        await Advance(4);
        var afterSmallWave = MoistureAt(HighMarkMeters);
        var foot = MoistureAt(ToeMeters);
        if (afterSmallWave.G > receded.G || afterSmallWave.R > receded.R || foot.G < 0.8f)
            throw new InvalidOperationException("A lower wave must refresh the foot independently of the high-water stain.");
        await CheckReset();
        GD.Print($"Rock run-up: high mark {high}, receded {receded}, after smaller wave {afterSmallWave}, foot {foot}.");
        Quit();
    }

    private void Strike(float speed) => _film.Strike(0, Contact, Vector2.Right, _clock, 0.18f, speed);

    private Color MoistureAt(int height)
    {
        int layer = Mathf.RoundToInt((height - RockFilmVolume.BottomMeters) / RockFilmVolume.LayerMeters);
        using var image = _film.Volume.Current.GetImage();
        return image.GetPixel(Column, layer * RockFilmVolume.Side + Column);
    }

    private bool HasOutflow()
    {
        using var image = _outflow.Texture.GetImage();
        return image.GetData().AsSpan().ContainsAnyExcept((byte)0);
    }

    private async Task Advance(int steps)
    {
        for (int step = 0; step < steps; step++)
        {
            _clock += Step;
            _outflow.Begin();
            _film.Advance(_clock, Step, _recededWaterline, _outflow);
            _outflow.Publish();
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task CheckReset()
    {
        _film.Clear();
        await Advance(1);
        using var previous = _film.Volume.Previous.GetImage();
        if (HasOutflow() || MoistureAt(ToeMeters).R > 0 || previous.GetData().AsSpan().ContainsAnyExcept((byte)0))
            throw new InvalidOperationException("Calm reset retained a wet-rock bracket or a delayed foam release.");
    }
}
