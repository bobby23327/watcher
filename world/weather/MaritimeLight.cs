using Godot;
using System;
using System.Runtime.CompilerServices;

[Tool]
public partial class MaritimeLight : WorldEnvironment, ISerializationListener
{
    private static readonly StringName UniformCompositorClouds = "compositor_clouds";
    private static readonly StringName UniformLightning = "lightning";
    private static readonly StringName UniformLightningCloudKm = "lightning_cloud_km";
    private static readonly StringName UniformLightningRadiusKm = "lightning_radius_km";
    private static readonly StringName UniformPouchField = "pouch_field";
    private static readonly StringName UniformSolarDirection = "solar_direction";

    public enum FlashShadowMode { Authored, SingleCascade, Disabled }
    internal enum SolarShadowMode { Authored = 0, FixedRadius = 1 }

    [ExportGroup("Directional Shadows")]
    [Export] public FlashShadowMode SheetLightningShadows { get; set; } = FlashShadowMode.Authored;
    [Export(PropertyHint.Range, "0,0.5,0.01")]
    public float SolarContactStrength { get; set; }
    [Export(PropertyHint.Range, "0,24,0.1,suffix:m")]
    public float SolarFirstCascadeMeters { get; set; }

    public static readonly Color NightAmbient = new Color("#717997");
    public static readonly Color DayAmbient = new Color("#bcc9d1");
    public static readonly Color NightHaze = new Color("#414b5a");
    public static readonly Color DayHaze = new Color("#a8b6bc");
    public static readonly Color DuskHaze = new Color("#95a3ae");
    private static readonly Color DawnHaze = new("#c2a6b4");
    private static readonly Color EveningHaze = new("#c4ab99");
    private static readonly Color TwilightAmbient = new("#9d9db5");
    private static readonly Color DaySkyFill = new("#c2cfda");
    private static readonly Color Sunrise = new("#ffc4ae");
    public static readonly Color Sunset = new Color("#ffb578");
    public static readonly Color Sunlight = new Color("#fff2e3");
    public static readonly Color StormLight = new Color("#c2ced1");
    private static readonly Color SquallSun = new("#fff2d3");
    private static readonly Color SquallSkyFill = new("#c4cdd1");
    private static readonly Color SquallHaze = new("#697981");
    private const float CloudDiffuseFraction = 0.14f;
    private const float SquallSunFogFraction = 0.12f;
    private const float MoonriseFadeAltitude = 0.012f;
    private const float MammatusShadeStart = 0.25f;
    private const float MammatusShadeFull = 0.90f;
    private const float MammatusDayAmbientReduction = 0.30f;
    private const float MammatusNightAmbientReduction = 0.60f;
    private const float MammatusDayFogReduction = 0.32f;
    private const float MammatusNightFogReduction = 0.70f;
    private const float MammatusFogSkyReduction = 0.91f;
    private const float MammatusMoonRetention = 0.10f;
    // Cloud cover scatters the remaining moonlight, suppressing the sharp clear-sky disc reflection on water.
    private const float MammatusMoonSpecularRetention = 0.06f;
    private const float PcfShadowAngularDistance = 0f;
    private const float FixedRadiusShadowBlur = 2f;
    private (float AngularDistance, float Blur) _authoredSolarShadow;
    private float _authoredMoonSpecular;
    internal SolarShadowMode SunShadowMode { get; private set; }
    public DirectionalLight3D Sun { get; private set; }
    public DirectionalLight3D Moon { get; private set; }
    public DirectionalLight3D Flash { get; private set; }
    public ShaderMaterial Clouds { get; private set; }
    private OmniLight3D _channelLight;
    private SpotLight3D _cloudSpill;
    private float _lastFlash;
    private float _cloudIrradiance;
    private float _cloudSpillEnergy;
    private Vector3 _wallCarriers = Vector3.One;
    private float _wallFogProximity;
    private bool _wallLighting;
    private const float ChannelLightEnergy = 4200f;
    private int _strike;
    private LightningPulse _lastPulse;
    private Vector3 _lastSolarDirection;
    private MaritimeDisplayCurve _displayCurve;
    private LightningChannel _channel;
    private SubViewport _pouchField;
    private ShaderMaterial _pouchFlow;
    private const float PouchSampleSeconds = 1f / 20f;
    private float _lastPouchSeconds = float.NegativeInfinity;
    private float _clearSkyFog;
    private static readonly ConditionalWeakTable<ShaderMaterial, CloudRenderEffect> CloudRenderers = new();
    private CloudRenderEffect _cloudRenderer;
    private SolarContactShadows _contactShadows;
    private Compositor _previousCompositor;
    private SeaCloudShadows _cloudShadows;
    private readonly record struct AirLighting(Color AmbientColor, Color FogColor, float SkyContribution,
        float Ambient, float Fog, float FogDensity, float AerialPerspective);

    public override void _Ready()
    {
        Sun = GetNode<DirectionalLight3D>("Sun");
        _authoredSolarShadow = (Sun.LightAngularDistance, Sun.ShadowBlur);
        Moon = GetNode<DirectionalLight3D>("Moon");
        _authoredMoonSpecular = Moon.LightSpecular;
        Flash = GetNode<DirectionalLight3D>("SheetLightning");
        _cloudSpill = GetNode<SpotLight3D>("CloudDischargeSpill");
        ConfigureDirectionalShadows();
        _channelLight = GetNode<OmniLight3D>("ChannelLight");
        Clouds = (ShaderMaterial)Environment.Sky.SkyMaterial;
        InitializeAtmosphere();
        if (Environment.AmbientLightSource != Godot.Environment.AmbientSource.Sky)
            Environment.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
        _clearSkyFog = Environment.FogSkyAffect;
        _pouchField = GetNode<SubViewport>("MammatusField");
        _pouchFlow = (ShaderMaterial)_pouchField.GetNode<ColorRect>("Flow").Material;
        CloudShaderSource.Set(Clouds, UniformPouchField, _pouchField.GetTexture());
        _channel = new LightningChannel { Name = "LightningChannel" };
        AddChild(_channel);
        _displayCurve = new MaritimeDisplayCurve(Environment, DisplayMode);
        RefreshDisplayCurve();
        if (RenderingServer.GetRenderingDevice() != null) InstallCloudRenderer();
    }

    internal void SetSolarShadowMode(SolarShadowMode mode)
    {
        var parameters = mode switch
        {
            SolarShadowMode.Authored => _authoredSolarShadow,
            SolarShadowMode.FixedRadius => (AngularDistance: PcfShadowAngularDistance, Blur: FixedRadiusShadowBlur),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
        };
        if (!IsInstanceValid(Sun)) throw new InvalidOperationException("Solar shadow settings require a ready sun.");
        if (mode == SunShadowMode) return;
        Sun.LightAngularDistance = parameters.AngularDistance;
        Sun.ShadowBlur = parameters.Blur;
        SunShadowMode = mode;
    }

    private void ConfigureDirectionalShadows()
    {
        if (!float.IsFinite(SolarContactStrength) || SolarContactStrength is < 0f or > 0.5f)
            throw new System.ArgumentOutOfRangeException(nameof(SolarContactStrength));
        if (!float.IsFinite(SolarFirstCascadeMeters) || SolarFirstCascadeMeters < 0f ||
            SolarFirstCascadeMeters >= Sun.DirectionalShadowMaxDistance * Sun.DirectionalShadowSplit3)
            throw new System.ArgumentOutOfRangeException(nameof(SolarFirstCascadeMeters));
        if (!System.Enum.IsDefined(SheetLightningShadows))
            throw new System.ArgumentOutOfRangeException(nameof(SheetLightningShadows));
        if (SheetLightningShadows == FlashShadowMode.SingleCascade)
            Flash.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal;
        if (SheetLightningShadows == FlashShadowMode.Disabled)
            Flash.ShadowEnabled = false;
        _cloudSpill.ShadowEnabled = Flash.ShadowEnabled;
        if (SolarFirstCascadeMeters == 0f) return;
        float firstSplit = SolarFirstCascadeMeters / Sun.DirectionalShadowMaxDistance;
        if (firstSplit >= Sun.DirectionalShadowSplit2)
            Sun.DirectionalShadowSplit2 = Mathf.Lerp(firstSplit, Sun.DirectionalShadowSplit3, 0.25f);
        Sun.DirectionalShadowSplit1 = firstSplit;
    }

    internal void UseVoyageShadowCascades()
    {
        const float sunCoverageMeters = 110f;
        const float sunContactMeters = 8f;
        Sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits;
        Sun.DirectionalShadowMaxDistance = sunCoverageMeters;
        Sun.DirectionalShadowSplit1 = Mathf.Max(sunContactMeters, SolarFirstCascadeMeters) / sunCoverageMeters;
        Moon.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits;
        if (SheetLightningShadows == FlashShadowMode.Authored)
            Flash.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal;
    }

    public override void _EnterTree()
    {
        if (Clouds != null && RenderingServer.GetRenderingDevice() != null) InstallCloudRenderer();
    }

    private void InstallCloudRenderer()
    {
        _cloudRenderer ??= new CloudRenderEffect();
        _cloudRenderer.JitterSampling = CloudJitter;
        _aerialPass ??= new MaritimeAerialPerspective(resolveWithClouds: true);
        if (AtmosphereMode == MaritimeAtmosphereMode.Physical && PhysicalOpaqueAerialPerspective)
            _atmosphere.PrepareAerialCompositor();
        if (SolarContactStrength > 0f) _contactShadows ??= new SolarContactShadows();
        CloudRenderers.Add(Clouds, _cloudRenderer);
        _previousCompositor = Compositor;
        Compositor = WithClouds(Compositor);
        CloudShaderSource.Set(Clouds, UniformCompositorClouds, true);
        ConnectCloudPublisher();
    }

    void ISerializationListener.OnBeforeSerialize()
    {
        if (IsInsideTree()) DisconnectCloudPublisher();
    }

    void ISerializationListener.OnAfterDeserialize()
    {
        if (!IsInsideTree() || _cloudRenderer == null) return;
        CloudRenderers.Add(Clouds, _cloudRenderer);
        ConnectCloudPublisher();
    }

    private void ConnectCloudPublisher() =>
        NodeSignal.Connect(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw, this, MethodName.PublishClouds);

    private void DisconnectCloudPublisher()
    {
        NodeSignal.Disconnect(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw, this, MethodName.PublishClouds);
        if (_cloudRenderer != null) CloudRenderers.Remove(Clouds);
    }

    internal Compositor WithClouds(Compositor previous)
    {
        if (_cloudRenderer == null || (previous?.CompositorEffects.Contains(_cloudRenderer) ?? false)) return previous;
        Godot.Collections.Array<CompositorEffect> effects = [];
        if (_contactShadows != null) effects.Add(_contactShadows);
        if (_aerialPass != null) effects.Add(_aerialPass);
        effects.Add(_cloudRenderer);
        if (previous != null) effects.AddRange(previous.CompositorEffects);
        return new Compositor { CompositorEffects = effects };
    }

    internal static CloudRenderEffect RendererFor(Godot.Environment environment) =>
        environment?.Sky?.SkyMaterial is ShaderMaterial sky && CloudRenderers.TryGetValue(sky, out var renderer)
            ? renderer : null;

    internal void MeasurePostSky()
    {
        if (_cloudRenderer == null) throw new InvalidOperationException("Post Sky timing requires a compositor.");
        _cloudRenderer.CaptureGpuTimings = true;
        _aerialPass.CaptureGpuTimings = true;
        if (_contactShadows != null) _contactShadows.CaptureGpuTimings = true;
    }

    internal void BindCloudShadows(SeaCloudShadows shadows) => _cloudShadows = shadows;

    internal CloudShaderSource.State TrackWeatherClouds(Action<CloudShaderSource.State> publish) =>
        _cloudRenderer?.TrackWeather(Clouds, publish);

    internal void InvalidateCloudHistory() => _cloudRenderer?.Invalidate();

    internal void InvalidateAuroraHistory() => _cloudRenderer?.InvalidateAurora();

    public void UseNativeCloudPreview(bool native)
    {
        if (_cloudRenderer == null) throw new System.InvalidOperationException("Cloud preview requires a compositor.");
        _atmosphere.UseNativeCloudPreview(native);
        _cloudRenderer.Enabled = !native;
        _cloudRenderer.Invalidate();
    }

    private LighthouseBeacon _beacon;
    private Func<float, OffshoreBeam> _captureOffshore;
    private ShaderMaterial _offshoreWater;
    private Ocean _offshoreSea;
    private LayeredRain _offshoreRain;
    private OffshoreBeam _publishedBeam;
    private bool _offshoreHandoff;
    internal OilPaintEffect OffshorePaint { private get; set; }

    internal void BindOffshoreBeacon(LighthouseBeacon beacon, Ocean sea, LayeredRain rain, Func<float, OffshoreBeam> capture)
    {
        _beacon = beacon ?? throw new ArgumentNullException(nameof(beacon));
        BindOffshoreSignal(capture ?? beacon.CaptureOffshore, sea, rain);
    }

    internal void BindOffshoreSignal(Func<float, OffshoreBeam> capture, Ocean sea, LayeredRain rain)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(rain);
        _offshoreWater = sea.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("The offshore beam requires the sea's shader material.");
        _captureOffshore = capture;
        _offshoreSea = sea;
        _offshoreRain = rain;
    }

    internal OffshoreBeam CaptureOffshore() => _captureOffshore?.Invoke(_offshoreSea.GlobalPosition.Y + _offshoreSea.TideLevel) ?? default;

    private void PublishOffshore(OffshoreBeam beam)
    {
        bool handoff = _beacon != null && beam.Active && beam.HasLanternGeometry && OffshorePaint != null;
        if (handoff != _offshoreHandoff)
        {
            _beacon.SetOffshoreHandoff(handoff);
            _offshoreHandoff = handoff;
        }
        if (beam != _publishedBeam)
        {
            beam.Apply(_offshoreWater);
            _publishedBeam = beam;
        }
        if (IsInstanceValid(_offshoreRain) && _offshoreRain.IsInsideTree())
        {
            _offshoreRain.PublishBeacon(beam);
            if (beam.Active) beam = beam with { RainDrift = _offshoreRain.BandDrift };
        }
        OffshorePaint?.PublishBeam(beam);
    }

    private void PublishClouds()
    {
        var beam = CaptureOffshore();
        PublishOffshore(beam);
        if (_contactShadows != null)
        {
            const float OpaqueSunEnergy = 1.85f;
            float strength = SolarContactStrength * Mathf.Clamp(Sun.LightEnergy / OpaqueSunEnergy, 0f, 1f);
            _contactShadows.Publish(Environment.GetRid(), _lastSolarDirection, strength);
        }
        _aerialPass?.Publish(Environment, Clouds, _cloudRenderer.Enabled && _atmosphere.UsesAerialCompositor,
            _atmosphere.UsesPhysicalLook, _wallCarriers.Z);
        var shadows = _cloudShadows is { CanCapture: true } ? _cloudShadows.Capture() : default;
        _cloudRenderer.Publish(Clouds, Environment, shadows, beam);
    }

    public override void _ExitTree()
    {
        DisconnectCloudPublisher();
        if (_cloudRenderer == null) return;
        CloudShaderSource.Set(Clouds, UniformCompositorClouds, false);
        _atmosphere?.SetAerialCompositorEnabled(false);
        if (Environment.FogEnabled != _authoredDistanceFog) Environment.FogEnabled = _authoredDistanceFog;
        Compositor = _previousCompositor;
        _contactShadows?.ReleaseOnRenderThread();
        _aerialPass?.ReleaseOnRenderThread();
        _cloudRenderer.ReleaseOnRenderThread();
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

    internal void Illuminate(Vector3 direction, Vector2 weather, float overcast, float islandGain, float rainRate = 0f) =>
        Illuminate(direction, new LunarObservation(-direction, 1f, 1f, false), weather, overcast, overcast, islandGain, islandGain, rainRate);

    internal void Illuminate(Vector3 direction, LunarObservation moon, Vector2 weather, float overcast,
        float islandGain, float solarCarrierGain, float rainRate = 0f) =>
        Illuminate(direction, moon, weather, overcast, overcast, islandGain, solarCarrierGain, rainRate);

    internal void Illuminate(Vector3 direction, LunarObservation moon, Vector2 weather, float overcast, float lunarOvercast,
        float islandGain, float solarCarrierGain, float rainRate = 0f)
    {
        if (!float.IsFinite(overcast) || !float.IsFinite(lunarOvercast))
            throw new ArgumentOutOfRangeException(nameof(overcast));
        var altitude = direction.Y;
        var daylight = Mathf.SmoothStep(-0.18f, 0.24f, altitude);
        var dusk = Mathf.SmoothStep(-0.24f, -0.04f, altitude) * (1.0f - Mathf.SmoothStep(0.02f, 0.27f, altitude));
        var sunset = Mathf.SmoothStep(-0.65f, 0.65f, -direction.X);
        // Fade in over the first seven degrees above the horizon, as in squall_daylight().
        float stormDay = weather.X * Mathf.SmoothStep(0f, 0.12f, altitude);
        var direct = DirectLight(direction, moon, weather, daylight, dusk, sunset, stormDay);
        var air = AirLight(daylight, dusk, sunset, weather, stormDay, rainRate);
        ApplyCloudLight(altitude, daylight, overcast, lunarOvercast, islandGain, solarCarrierGain, direct, air);
        UpdateAtmosphere(direction, weather, rainRate);
        PublishAerialPerspective(air.AerialPerspective);
        PublishMoon(moon);
        UpdatePainterlyFinish(altitude);
        if (_lastSolarDirection == direction) return;
        CloudShaderSource.Set(Clouds, UniformSolarDirection, direction);
        _lastSolarDirection = direction;
    }

    private void ApplyCloudLight(float altitude, float daylight, float overcast, float lunarOvercast,
        float islandGain, float solarCarrierGain, Vector2 direct, in AirLighting air)
    {
        float shade = Mathf.SmoothStep(MammatusShadeStart, MammatusShadeFull, overcast);
        float moonShade = Mathf.SmoothStep(MammatusShadeStart, MammatusShadeFull, lunarOvercast);
        float ambientReduction = Mathf.Lerp(MammatusNightAmbientReduction, MammatusDayAmbientReduction, daylight);
        float fogReduction = Mathf.Lerp(MammatusNightFogReduction, MammatusDayFogReduction, daylight);
        float scattered = altitude > 0f ? CloudDiffuseFraction * direct.X * (1f - islandGain) : 0f;
        float fill = air.Ambient * (1f - ambientReduction * shade) + scattered;
        Sun.LightEnergy = direct.X * (altitude >= 0 ? solarCarrierGain : 1f) * _wallCarriers.X;
        float moonTransmission = Mathf.Lerp(1f, MammatusMoonRetention, moonShade);
        Moon.LightEnergy = direct.Y * moonTransmission * (altitude < 0 ? islandGain : 1f) * _wallCarriers.Y;
        Moon.LightSpecular = _authoredMoonSpecular * Mathf.Lerp(1f, MammatusMoonSpecularRetention, moonShade);
        if (_wallLighting) _cloudShadows.SetWallOpenFill(air.AmbientColor.SrgbToLinear() * fill);
        PublishAirLight(air, fill * _wallCarriers.Z, air.Fog * (1f - fogReduction * shade) * _wallCarriers.Z,
            _clearSkyFog * (1f - MammatusFogSkyReduction * shade));
    }

    private void PublishAirLight(in AirLighting light, float ambient, float fog, float skyAffect)
    {
        var environment = Environment;
        if (environment.AmbientLightSkyContribution != light.SkyContribution)
            environment.AmbientLightSkyContribution = light.SkyContribution;
        if (environment.AmbientLightColor != light.AmbientColor) environment.AmbientLightColor = light.AmbientColor;
        if (environment.AmbientLightEnergy != ambient) environment.AmbientLightEnergy = ambient;
        if (environment.FogLightColor != light.FogColor) environment.FogLightColor = light.FogColor;
        if (environment.FogLightEnergy != fog) environment.FogLightEnergy = fog;
        if (environment.FogSkyAffect != skyAffect) environment.FogSkyAffect = skyAffect;
        if (environment.FogDensity != light.FogDensity) environment.FogDensity = light.FogDensity;
    }

    internal void SetWallLight(bool active, Vector3 carriers, float nearby)
    {
        _wallLighting = active;
        _wallCarriers = carriers;
        _wallFogProximity = nearby;
    }

    private float HorizonFogMix(float clearMix)
    {
        const float HorizonSkyFraction = 0.87f;
        return Mathf.Lerp(clearMix, HorizonSkyFraction, _wallFogProximity) * _wallCarriers.Z;
    }

    internal void IlluminateDischarge(LightningStrike strike, LightningPulse pulse)
    {
        if (_strike == strike.Number && _lastPulse == pulse) return;
        bool started = strike.Number != 0 && strike.Number != _strike;
        _strike = strike.Number;
        if (started)
        {
            if (strike.ReachesSea) PlaceChannelLight(strike);
            CloudShaderSource.Set(Clouds, UniformLightningRadiusKm, strike.CloudRadiusKm);
            if (!strike.ReachesSea) _cloudSpill.SpotRange = Mathf.Clamp(strike.CloudRadiusKm * 1600f, 1100f, 3600f);
        }
        float glow = pulse.Cloud;
        if (started || (glow > 0 && pulse.CloudTravel != _lastPulse.CloudTravel))
            AimCloudLight(strike.Cloud.Lerp(strike.End, pulse.CloudTravel), strike.ReachesSea);
        _lastPulse = pulse;
        if (glow != _lastFlash)
        {
            CloudShaderSource.Set(Clouds, UniformLightning, glow);
            _lastFlash = glow;
        }
        Flash.LightEnergy = strike.ReachesSea ? glow * _cloudIrradiance : 0f;
        _cloudSpill.LightEnergy = strike.ReachesSea ? 0f : glow * _cloudSpillEnergy;
        _cloudSpill.Visible = _cloudSpill.LightEnergy > 0f;
        Flash.Visible = Flash.LightEnergy > 0f;
        _channelLight.LightEnergy = strike.ReachesSea ? ChannelLightEnergy * pulse.Core : 0f;
        _channelLight.Visible = _channelLight.LightEnergy > 0f;
        _channel.Illuminate(strike, pulse);
    }

    internal void RebaseDischarge(LightningStrike strike)
    {
        if (strike.Number == 0 || strike.Number != _strike) return;
        if (strike.ReachesSea) PlaceChannelLight(strike);
        _channel.Rebase(strike);
        if (_lastPulse.Cloud > 0f) AimCloudLight(strike.Cloud.Lerp(strike.End, _lastPulse.CloudTravel), strike.ReachesSea);
    }

    // The lower channel lights the waves at grazing incidence.
    private void PlaceChannelLight(LightningStrike strike) => _channelLight.GlobalPosition = strike.End.Lerp(strike.Cloud, 0.085f);

    private void AimCloudLight(Vector3 cloudPosition, bool reachesSea)
    {
        CloudShaderSource.Set(Clouds, UniformLightningCloudKm, cloudPosition * 0.001f);
        // Each discharge illuminates the scene with only one of these two lights.
        if (reachesSea) AimSheetFlash(cloudPosition);
        else AimCloudSpill(cloudPosition);
    }

    private void AimCloudSpill(Vector3 cloudPosition)
    {
        const float CloudExitEnergy = 180f;
        const float TransportHeightMetres = 720f;
        _cloudSpill.GlobalPosition = cloudPosition;
        float height = Mathf.Max(0f, cloudPosition.Y - Flash.GlobalPosition.Y);
        _cloudSpillEnergy = CloudExitEnergy * Mathf.Exp(-height / TransportHeightMetres);
    }

    private void AimSheetFlash(Vector3 cloudPosition)
    {
        const float CloudLightRange = 1350f;
        var toCloud = cloudPosition - Flash.GlobalPosition;
        var direction = toCloud.Normalized();
        Flash.LookAt(Flash.GlobalPosition - direction, Mathf.Abs(direction.Y) > 0.999f ? Vector3.Forward : Vector3.Up);
        _cloudIrradiance = 0.56f / (1f + toCloud.LengthSquared() / (CloudLightRange * CloudLightRange));
    }

    private Vector2 DirectLight(Vector3 direction, LunarObservation moon, Vector2 weather,
        float daylight, float dusk, float sunset, float stormDay)
    {
        Sun.LookAt(Sun.GlobalPosition - direction);
        Moon.LookAt(Moon.GlobalPosition - moon.Direction);
        var sunColor = _atmosphere.Palette(Sunlight, _atmosphere.Palette(Sunrise, Sunset, sunset), dusk)
            .Lerp(StormLight, weather.X * 0.84f);
        Sun.LightColor = sunColor.Lerp(SquallSun, stormDay);
        float beamEnergy = Mathf.Lerp(Mathf.Lerp(1.95f, 1.36f, weather.Y), 0.98f, weather.X);
        float sunEnergy = SolarTransmission(direction.Y) * beamEnergy;
        Sun.LightVolumetricFogEnergy = Mathf.Lerp(1f, SquallSunFogFraction, stormDay);
        float moonrise = Mathf.SmoothStep(0f, MoonriseFadeAltitude, moon.Direction.Y);
        float moonEnergy = moonrise * (1.0f - daylight) * (0.26f - weather.X * 0.17f) * moon.Brightness;
        Sun.Visible = sunEnergy > 0.001f;
        Moon.Visible = moonEnergy > 0.001f;
        return new(sunEnergy, moonEnergy);
    }

    private static float SolarTransmission(float height)
    {
        const float ClearAirOpticalDepth = 0.115f;
        const float HorizonPathFloor = 0.035f;
        // Grazing light travels through a longer column of air. Fade the visible disc across the horizon.
        float path = 1f / (Mathf.Max(0f, height) + HorizonPathFloor);
        return Mathf.SmoothStep(0f, 0.018f, height) * Mathf.Exp(-ClearAirOpticalDepth * (path - 1f));
    }

    private AirLighting AirLight(float daylight, float dusk, float sunset, Vector2 weather, float stormDay, float rainRate)
    {
        float fair = (1f - weather.X) * (1f - weather.Y);
        float sky = daylight * (0.20f * fair + 0.26f * weather.X);
        var ambientColor = NightAmbient.Lerp(DayAmbient.Lerp(DaySkyFill, fair), daylight)
            .Lerp(TwilightAmbient, fair * dusk).Lerp(SquallSkyFill, stormDay);
        float ambient = Mathf.Lerp(0.28f, 0.69f, daylight) + 0.07f * dusk + 0.18f * stormDay;
        var twilightHaze = DuskHaze.Lerp(_atmosphere.Palette(DawnHaze, EveningHaze, sunset), fair);
        var fogColor = _atmosphere.Palette(NightHaze.Lerp(DayHaze, daylight), twilightHaze, dusk)
            .Lerp(SquallHaze, stormDay);
        // Distant spray takes its light from the same sky as the waves behind it.
        float aerial = HorizonFogMix(0.30f * fair * dusk + 0.52f * stormDay);
        float fog = Mathf.Lerp(0.45f, 1.0f, Mathf.Max(daylight, dusk));
        return new(ambientColor, fogColor, sky, ambient, fog, FogDensity(daylight, dusk, fair, weather, stormDay, rainRate), aerial);
    }

    private float FogDensity(float daylight, float dusk, float fair, Vector2 weather, float stormDay, float rainRate)
    {
        const float FairDayExtinction = 0.00028f;
        const float BackgroundExtinction = 0.0015f;
        const float FairTwilightExtinction = 0.00078f;
        const float LowSunSquallExtinction = 0.0039f;
        const float DeadCalmExtinction = 0.0013f;
        const float RainExtinctionScale = 0.75f;
        const float FullRainFogReductionRate = 2.5f;
        float fairDay = daylight * (1f - dusk) * fair;
        float fairExtinction = Mathf.Lerp(BackgroundExtinction, FairDayExtinction, fairDay);
        float extinction = Mathf.Lerp(fairExtinction, FairTwilightExtinction, fair * dusk)
            + (weather.X - stormDay) * LowSunSquallExtinction + weather.Y * DeadCalmExtinction;
        float rainWeight = Mathf.SmoothStep(0, FullRainFogReductionRate, rainRate);
        const float ClearAirFogRelief = 0.83f;
        return extinction * Mathf.Lerp(1f, RainExtinctionScale, rainWeight)
            * (1f - ClearAirFogRelief * _wallFogProximity * _wallCarriers.Z);
    }

}
