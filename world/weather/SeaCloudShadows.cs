using Godot;
using System;

[Tool]
public partial class SeaCloudShadows : Node
{
    public const float DomainMeters = 8192.0f;
    public const int MapSide = 96;
    public const float SampleInterval = 0.30f;
    private const float MaxSunTurnCosine = 0.9994f;
    private const float HorizonFadeEnd = 0.035f;
    private const string ProjectionShader = "res://world/weather/sea_cloud_projection.gdshader";
    private readonly SubViewport[] _targets = new SubViewport[2];
    private readonly ShaderMaterial[] _projection = new ShaderMaterial[2];
    private ShaderMaterial _sky;
    private static readonly StringName[] TransportParameters =
        { "cloud_drift", "cell_axis", "storm_cell", "anvil_slip", "compact_cell", "mammatus_cover", "rain_slope", "pouch_field",
          "hp_forward", "hp_rear", "hp_hook" };
    private Vector3 _lastSun;
    private int _latest;
    private float _age;
    private bool _valid;
    private bool _sampleIsland, _pendingLight;
    private bool _canReadLight;
    public float IslandTransmission { get; private set; } = 1f;

    public override void _EnterTree() => RenderingServer.FramePostDraw += ReadIslandLight;
    public override void _ExitTree() => RenderingServer.FramePostDraw -= ReadIslandLight;

    private void ReadIslandLight()
    {
        if (!_pendingLight) return;
        _pendingLight = false;
        using var map = _targets[_latest].GetTexture().GetImage();
        int mid = MapSide / 2;
        IslandTransmission = 0.25f * (map.GetPixel(mid, mid).G + map.GetPixel(mid - 1, mid).G
            + map.GetPixel(mid, mid - 1).G + map.GetPixel(mid - 1, mid - 1).G);
    }

    public void Setup(ShaderMaterial sky, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(water);
        if (_targets[0] != null) throw new InvalidOperationException("The sea cloud cache is already bound.");
        var banks = sky.GetShaderParameter("vapor").As<Texture2D>();
        var billows = sky.GetShaderParameter("billows").As<Texture3D>();
        if (banks == null || billows == null)
            throw new InvalidOperationException("Sea and sky require the same cloud density textures.");
        var shader = GD.Load<Shader>(ProjectionShader);
        _sky = sky;
        _canReadLight = RenderingServer.GetRenderingDevice() != null;
        for (int i = 0; i < _targets.Length; i++)
            CreateProjection(i, shader, banks, billows);
        water.SetShaderParameter("sea_cloud_domain_m", DomainMeters);
    }

    private void CreateProjection(int index, Shader shader, Texture2D banks, Texture3D billows)
    {
        var target = new SubViewport { Name = $"CloudMap{index}", Disable3D = true, UseHdr2D = true,
            Size = new Vector2I(MapSide, MapSide), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var pass = new ShaderMaterial { Shader = shader };
        pass.SetShaderParameter("vapor", banks);
        pass.SetShaderParameter("billows", billows);
        pass.SetShaderParameter("shadow_domain_m", DomainMeters);
        target.AddChild(new ColorRect { Size = target.Size, Material = pass });
        AddChild(target);
        _targets[index] = target;
        _projection[index] = pass;
    }

    public void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, bool sampleIsland = false)
    {
        if (_targets[0] == null) throw new InvalidOperationException("Bind the sea cloud cache before updating it.");
        if (delta < 0 || !float.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(cloudClock)) throw new ArgumentOutOfRangeException(nameof(cloudClock));
        if (!sun.IsFinite() || !sun.IsNormalized()) throw new ArgumentException("Expected a unit solar direction.", nameof(sun));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        float daylight = Mathf.SmoothStep(0.0f, HorizonFadeEnd, sun.Y);
        water.SetShaderParameter("sea_cloud_active", daylight);
        SetIslandSampling(sampleIsland && _canReadLight);
        if (daylight <= 0.0f && !_sampleIsland)
        {
            _valid = false;
            return;
        }
        _age += delta;
        var source = sun.Y < 0f ? -sun : sun;
        bool reset = !_valid || _lastSun.Dot(source) < MaxSunTurnCosine || delta > SampleInterval;
        if (reset || _age >= SampleInterval)
            Publish(water, source, weather, cloudClock, reset);
        water.SetShaderParameter("sea_cloud_blend", Mathf.Clamp(_age / SampleInterval, 0, 1));
    }

    private void SetIslandSampling(bool enabled)
    {
        if (enabled == _sampleIsland) return;
        _sampleIsland = enabled;
        _valid = _pendingLight = false;
        IslandTransmission = 1f;
    }

    private void Publish(ShaderMaterial water, Vector3 sun, Vector2 weather, float clock, bool reset)
    {
        int previous = _latest;
        _latest = 1 - previous;
        var pass = _projection[_latest];
        pass.SetShaderParameter("sun_direction", sun);
        pass.SetShaderParameter("squall", weather.X);
        pass.SetShaderParameter("anomaly", weather.Y);
        pass.SetShaderParameter("cloud_clock", clock);
        foreach (var parameter in TransportParameters)
            pass.SetShaderParameter(parameter, _sky.GetShaderParameter(parameter));
        _targets[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        water.SetShaderParameter("sea_cloud_earlier", _targets[reset ? _latest : previous].GetTexture());
        water.SetShaderParameter("sea_cloud_later", _targets[_latest].GetTexture());
        _lastSun = sun;
        _valid = true;
        _pendingLight = _sampleIsland;
        _age = reset ? 0.0f : _age % SampleInterval;
    }
}
