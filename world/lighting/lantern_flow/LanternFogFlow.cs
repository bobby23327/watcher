using Godot;
using System;

public partial class LanternFogFlow : Node3D, ILanternMistDensity, IEnvironmentPlayback, IWindReceiver
{
    private const float ClearReach = 29f, StormReach = 36f, CalmReach = 23f;
    private const float TransitionMetres = 6f, BlendSeconds = 0.35f;
    private static readonly StringName DensityGrid = "density_grid", EnableGrid = "enable_grid", MarineAir = "marine_air";
    private FogVolume _volume;
    private ShaderMaterial _fog;
    private readonly LanternFogTransport.Batch _simulation = new();
    private LanternDensityTexture _texture;
    private byte[] _visible = new byte[LanternFogTransport.CellCount];
    private float _elapsed;
    private bool _published;
    private HorizontalWind? _measuredWind;
    public float GridMix { get; private set; }
    public float EnvironmentRate { private get; set; } = 1;

    public void SetWind(HorizontalWind wind) => _measuredWind = wind;

    public override void _Ready()
    {
        _volume = GetParent() as FogVolume ?? throw new InvalidOperationException("LanternFlow needs a FogVolume parent.");
        Position = LanternFlowDomain.Centre;
        _fog = _volume.Material as ShaderMaterial ?? throw new InvalidOperationException("LanternFlow needs a fog shader.");
        if (!_fog.ResourceLocalToScene)
            throw new InvalidOperationException("Lantern fog must own its material to isolate local density grids.");
        if (RenderingServer.GetRenderingDevice() == null)
        {
            SetProcess(false);
            return;
        }
        _texture = new LanternDensityTexture(_visible);
        _fog.SetShaderParameter(DensityGrid, _texture.Texture);
        _fog.SetShaderParameter(EnableGrid, GridMix);
        SetProcess(true);
    }

    public override void _Process(double deltaSeconds)
    {
        var observer = GetViewport().GetCamera3D();
        Vector2 weather = (Vector2)_fog.GetShaderParameter(MarineAir);
        float target = observer == null ? 0f : Influence(_volume.ToLocal(observer.GlobalPosition), weather);
        float delta = (float)deltaSeconds;
        if (EnvironmentRate > 0) PublishCompleted(target > 0f);
        SetInfluence(_published ? target : 0f, delta);
        if (target <= 0f)
        {
            _elapsed = 0;
            return;
        }
        // One batch owns the staging grid until it completes.
        _elapsed = Mathf.Min(_elapsed + delta * EnvironmentRate,
            2f * Mathf.Max(1, EnvironmentRate) * LanternFogTransport.StepSeconds);
        if (EnvironmentRate > 0 && !_simulation.IsPending && _elapsed >= LanternFogTransport.StepSeconds)
            QueueStep(LocalVentilation(weather));
    }

    private static float Influence(Vector3 localEye, Vector2 weather)
    {
        float reach = Mathf.Lerp(Mathf.Lerp(ClearReach, StormReach, weather.X), CalmReach, weather.Y);
        return 1f - Mathf.SmoothStep(reach - TransitionMetres, reach, localEye.DistanceTo(LanternFlowDomain.Centre));
    }

    private Vector2 LocalVentilation(Vector2 weather)
    {
        if (_measuredWind is not HorizontalWind wind) return LanternAirflow.PresetVentilation(weather);
        var direction = new Vector3(wind.Heading.X, 0f, wind.Heading.Y);
        var local = _volume.GlobalBasis.Orthonormalized().Inverse() * direction;
        return new Vector2(local.X, local.Z) * LanternAirflow.ShelteredSpeed(wind.Speed);
    }

    private void QueueStep(Vector2 ventilation)
    {
        int steps = Mathf.FloorToInt(_elapsed / LanternFogTransport.StepSeconds);
        _elapsed -= steps * LanternFogTransport.StepSeconds;
        _simulation.Queue(ventilation, steps);
    }

    private void PublishCompleted(bool visible)
    {
        byte[] previous = _visible;
        if (!_simulation.TryPublish(visible, ref _visible)) return;
        _texture.Upload(previous, _visible);
        _published = true;
    }

    private void SetInfluence(float target, float delta)
    {
        float mix = Mathf.MoveToward(GridMix, target, delta / BlendSeconds);
        if (mix == GridMix) return;
        GridMix = mix;
        _fog.SetShaderParameter(EnableGrid, mix);
    }

    public float SampleDensity(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(worldPosition));
        return LanternFlowDomain.Sample(_visible, _volume.ToLocal(worldPosition));
    }

    public override void _ExitTree()
    {
        _simulation.DiscardPendingPublication();
        _elapsed = 0f;
        GridMix = 0f;
        ReleaseDensityTexture();
        RequestReady();
    }

    private void ReleaseDensityTexture()
    {
        if (_texture == null) return;
        _fog.SetShaderParameter(EnableGrid, 0f);
        _fog.SetShaderParameter(DensityGrid, default(Variant));
        _texture.Dispose();
        _texture = null;
    }
}
