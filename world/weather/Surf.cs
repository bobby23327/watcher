using Godot;
using System;

[Tool]
public partial class Surf : MultiMeshInstance3D
{
    public enum SprayResolution { Full, Half }

    private SprayResolution _resolution = SprayResolution.Full;
    private ShoreSprayEmitter _half;
    [Export]
    public SprayResolution Resolution
    {
        get => _resolution;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _resolution = value;
            ApplyResolution();
        }
    }

    internal SubViewport HalfSprayViewport => _half?.View;
    private readonly ShoreImpactFeedback _feedback = new();
    private CoastalImpactGpu _impacts;
    private CoastalSprayDraw _draw;
    private CoastalAirField _air;
    private Func<Vector3, AirConditions> _airAt;
    private Vector2 _regionalWind;
    internal event Action<Vector3, float> RockStruck;
    internal Texture2D Events => _impacts?.Events;
    internal CoastalImpactCell[] Cells { get; private set; } = [];

    internal void BindSea(Vector2 wind)
    {
        SetAirVelocity(wind * HorizontalWind.FairSpeed);
        if (RenderingServer.GetRenderingDevice() == null) return;
        _impacts = new CoastalImpactGpu();
        _draw = new CoastalSprayDraw(this, _impacts.Events);
        ApplyResolution();
        if (_airAt != null) BindAtmosphere(_airAt);
    }

    private void ApplyResolution()
    {
        if (_draw == null) return;
        if (_resolution == SprayResolution.Half)
            _half ??= ShoreSprayHalfView.Register(this, _draw);
        _half?.SetEnabled(_resolution == SprayResolution.Half);
    }

    internal void BindAtmosphere(Func<Vector3, AirConditions> airAt)
    {
        ArgumentNullException.ThrowIfNull(airAt);
        if (_airAt == airAt && _air != null) return;
        _airAt = airAt;
        if (_draw == null) return;
        _air?.Dispose();
        _air = new CoastalAirField(airAt);
        _air.Update(0, GlobalTransform);
        _draw.SetWindField(_air.Texture);
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        Cells = cells ?? throw new ArgumentNullException(nameof(cells));
        _impacts?.Rebuild(cells);
        _draw?.Rebuild(cells);
        _feedback.Rebuild(cells.Length);
    }

    internal void SetAirVelocity(Vector2 velocity)
    {
        if (!velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(velocity));
        _regionalWind = velocity;
    }

    internal void SetSkyFill(Vector3 skyFill) => _draw?.SetSkyFill(skyFill);

    internal void Advance(float clock, Vector2 heading, Vector2 weather, ShaderMaterial water, FftSea fft, CoastalBathymetry bed, float rise)
    {
        float activity = 1 - weather.Y;
        _impacts?.Advance(clock, heading, activity, water);
        _air?.Update(clock, GlobalTransform);
        _draw?.BindMistWaterline(fft, bed, rise);
        _draw?.Advance(clock, _regionalWind, activity);
        var observer = GetViewport().GetCamera3D();
        if (RockStruck != null && observer != null && weather.X > 0 && activity > 0)
            _feedback.Observe(clock, heading, ToLocal(observer.GlobalPosition), Cells, fft, bed, rise, PublishStrike);
    }

    private void PublishStrike(Vector3 local, float speed) => RockStruck?.Invoke(ToGlobal(local), speed);

    public override void _ExitTree()
    {
        _half?.Dispose();
        _half = null;
        _draw?.Dispose();
        _draw = null;
        _impacts?.Dispose();
        _impacts = null;
        _air?.Dispose();
        _air = null;
    }
}
