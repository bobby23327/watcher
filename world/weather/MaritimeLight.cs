using Godot;

[Tool]
public partial class MaritimeLight : WorldEnvironment
{
    public static readonly Color NightAmbient = new Color("#717997");
    public static readonly Color DayAmbient = new Color("#bcc9d1");
    public static readonly Color NightHaze = new Color("#414b5a");
    public static readonly Color DayHaze = new Color("#a8b6bc");
    public static readonly Color DuskHaze = new Color("#95a3ae");
    public static readonly Color Sunset = new Color("#ffbf79");
    public static readonly Color Sunlight = new Color("#fff0d9");
    public static readonly Color StormLight = new Color("#c2ced1");
    public const float SkySampleSeconds = 0.3f;
    public const float FlashPeriodSeconds = 22.7f;
    public DirectionalLight3D Sun { get; private set; }
    public DirectionalLight3D Moon { get; private set; }
    public DirectionalLight3D Flash { get; private set; }
    public ShaderMaterial Clouds { get; private set; }
    private float _elapsed = SkySampleSeconds;
    private float _lastFlash = 0.0f;
    private MaritimeDisplayCurve _displayCurve;
    private LightningChannel _channel;
    private SubViewport _pouchField;
    private ShaderMaterial _pouchFlow;
    private const float PouchSampleSeconds = 1f / 20f;
    private float _lastPouchSeconds = float.NegativeInfinity;
    private float _clearSkyFog;

    public override void _Ready()
    {
        Sun = GetNode<DirectionalLight3D>("Sun");
        Moon = GetNode<DirectionalLight3D>("Moon");
        Flash = GetNode<DirectionalLight3D>("SheetLightning");
        Clouds = (ShaderMaterial)Environment.Sky.SkyMaterial;
        _clearSkyFog = Environment.FogSkyAffect;
        _pouchField = GetNode<SubViewport>("MammatusField");
        _pouchFlow = (ShaderMaterial)_pouchField.GetNode<ColorRect>("Flow").Material;
        Clouds.SetShaderParameter("pouch_field", _pouchField.GetTexture());
        _channel = new LightningChannel { Name = "LightningChannel" };
        AddChild(_channel);
        _displayCurve = new MaritimeDisplayCurve(Environment);
        RefreshDisplayCurve();
    }

    internal void UpdatePouches(float seconds)
    {
        if (Mathf.Abs(seconds - _lastPouchSeconds) < PouchSampleSeconds) return;
        _lastPouchSeconds = seconds;
        _pouchFlow.SetShaderParameter("flow_seconds", seconds);
        _pouchField.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    public override void _Notification(int what)
    {
        if ((what == NotificationWMOutputMaxLinearValueChanged || what == NotificationPostEnterTree) && _displayCurve != null)
            RefreshDisplayCurve();
    }

    private void RefreshDisplayCurve()
    {
        var enabled = DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput)
            && DisplayServer.WindowIsHdrOutputEnabled(GetWindow().GetWindowId());
        _displayCurve.SetHdrEnabled(enabled);
    }

    public void Illuminate(Vector3 direction, Vector2 weather, float seconds, float delta, ShaderMaterial water,
        float overcast = 0, float cellTransmission = 1)
    {
        var altitude = direction.Y;
        var daylight = Mathf.SmoothStep(-0.18f, 0.24f, altitude);
        var dusk = Mathf.SmoothStep(-0.24f, -0.04f, altitude) * (1.0f - Mathf.SmoothStep(0.02f, 0.27f, altitude));
        DirectLight(direction, weather, daylight, dusk);
        AirLight(daylight, dusk, weather);
        float shade = Mathf.SmoothStep(0.25f, 0.90f, overcast);
        Sun.LightEnergy *= 1f - 0.78f * shade;
        Moon.LightEnergy *= 1f - 0.65f * shade;
        Environment.AmbientLightEnergy *= 1f - 0.30f * shade;
        Environment.FogLightEnergy *= 1f - 0.32f * shade;
        Environment.FogSkyAffect = _clearSkyFog * (1f - 0.91f * shade);
        ApplyCellShadow(direction.Y, cellTransmission, water);
        var lightning = SheetFlash(seconds) * weather.X;
        Flash.LightEnergy = lightning * 3.4f;
        _channel.Illuminate(lightning, Mathf.FloorToInt(seconds / FlashPeriodSeconds), Flash.GlobalBasis.Z);
        water.SetShaderParameter("solar_direction", direction);
        _elapsed += delta;
        if (_elapsed >= SkySampleSeconds || Mathf.Abs(lightning - _lastFlash) > 0.035f)
        {
            Clouds.SetShaderParameter("solar_direction", direction);
            Clouds.SetShaderParameter("lightning", lightning);
            _lastFlash = lightning;
            _elapsed = 0.0f;
        }
    }

    private void ApplyCellShadow(float solarAltitude, float transmission, ShaderMaterial water)
    {
        // The finite source and scattered light soften the island-scale shadow; the sea has its own spatial map.
        float key = Mathf.Lerp(0.22f, 1f, transmission);
        if (solarAltitude >= 0) Sun.LightEnergy *= key;
        else Moon.LightEnergy *= key;
        water.SetShaderParameter("island_solar_gain", solarAltitude >= 0 ? key : 1f);
    }

    private void DirectLight(Vector3 direction, Vector2 weather, float daylight, float dusk)
    {
        Sun.LookAt(Sun.GlobalPosition - direction);
        Moon.LookAt(Moon.GlobalPosition + direction);
        Sun.LightColor = Sunlight.Lerp(Sunset, dusk).Lerp(StormLight, weather.X * 0.84f);
        Sun.LightEnergy = Mathf.SmoothStep(-0.032f, 0.22f, direction.Y) * (1.85f - 1.36f * weather.X - 0.52f * weather.Y);
        Moon.LightEnergy = (1.0f - daylight) * (0.26f - weather.X * 0.17f);
        Sun.Visible = Sun.LightEnergy > 0.001f;
        Moon.Visible = Moon.LightEnergy > 0.001f;
    }

    private void AirLight(float daylight, float dusk, Vector2 weather)
    {
        Environment.AmbientLightColor = NightAmbient.Lerp(DayAmbient, daylight);
        Environment.AmbientLightEnergy = (Mathf.Lerp(0.28f, 0.86f, daylight) + 0.19f * dusk) * (1.0f - weather.X * 0.28f);
        Environment.FogLightColor = NightHaze.Lerp(DayHaze, daylight).Lerp(DuskHaze, dusk);
        Environment.FogLightEnergy = Mathf.Lerp(0.45f, 1.0f, Mathf.Max(daylight, dusk));
        Environment.FogDensity = 0.0015f + weather.X * 0.0039f + weather.Y * 0.0013f + dusk * 0.0015f;
    }

    private float SheetFlash(float seconds)
    {
        var phase = seconds % FlashPeriodSeconds;
        return Mathf.Exp(-Mathf.Abs(phase - 13.2f) * 20.0f) + Mathf.Exp(-Mathf.Abs(phase - 13.54f) * 10.0f);
    }
}
