using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;
using OcclusionQuality = Godot.RenderingServer.EnvironmentSsaoQuality;
using SolarShadowMode = MaritimeLight.SolarShadowMode;

public partial class QualitySettingsPage : GridContainer, ISettingsPage
{
    public event Action Edited;
    private const int FixedRadiusOption = (int)ShadowFilter.Max;
    private static readonly string[] AuthoredSunShadowOptions = ["UI_SETTINGS_HARD_SHADOWS",
        "UI_SETTINGS_VERY_LOW", "UI_SETTINGS_LOW", "UI_SETTINGS_MEDIUM", "UI_SETTINGS_HIGH", "UI_SETTINGS_VERY_HIGH"];
    private static readonly string[] StationSunShadowOptions = [..AuthoredSunShadowOptions, "UI_SETTINGS_SHADOW_PERFORMANCE"];
    private static readonly LighthouseBeacon.BeamQuality[] BeamOptions =
        [LighthouseBeacon.BeamQuality.Off, LighthouseBeacon.BeamQuality.Economy, LighthouseBeacon.BeamQuality.High];
    private readonly List<float> _scales = [0.5f, 0.67f, 0.75f, 0.85f, 1f, 1.25f];
    private readonly List<Vector2I> _fogLevels = [new(32, 32), new(64, 64), new(96, 96), new(128, 128)];
    private SettingsChoice _scale, _msaa, _shadows, _occlusion, _fog, _spray, _offshore;
    private Surf _surf;
    private LighthouseSignal _beacon;
    private MaritimeLight _solarLight;

    public override void _Ready()
    {
        _scale = Bind("%RenderScale");
        _msaa = Bind("%Msaa");
        _shadows = Bind("%SunShadows");
        _occlusion = Bind("%Occlusion");
        _fog = Bind("%Fog");
        _spray = Bind("%ShoreSpray");
        _offshore = Bind("%OffshoreBeam");
    }

    internal void BindShore(Surf surf) => _surf = surf ?? throw new ArgumentNullException(nameof(surf));

    internal void BindBeacon(LighthouseSignal beacon) => _beacon = beacon ?? throw new ArgumentNullException(nameof(beacon));

    internal void BindSolarLight(MaritimeLight lighting) =>
        _solarLight = lighting ?? throw new ArgumentNullException(nameof(lighting));

    internal RenderQuality Current() =>
        RenderQuality.Current(GetViewport(), _surf, _beacon, _solarLight);

    private SettingsChoice Bind(string path)
    {
        var choice = GetNode<SettingsChoice>(path);
        choice.ValueChanged += () => Edited?.Invoke();
        return choice;
    }

    public void Capture(ConfigFile state) => Current().Write(state);

    public void Edit(ConfigFile state)
    {
        var quality = Current().Read(state);
        int scale = IncludeCustom(_scales, quality.Scale);
        int fog = IncludeCustom(_fogLevels, quality.Fog);
        _scale.SetOptions(_scales.Select(Percent), scale);
        _fog.SetOptions(_fogLevels.Select(FogLabel), fog);
        _msaa.SetOptions([UiText.Label("UI_SETTINGS_OFF"), "2×", "4×", "8×"], (int)quality.Msaa);
        int shadow = quality.SunShadowMode == SolarShadowMode.FixedRadius ? FixedRadiusOption : (int)quality.SunShadows;
        _shadows.SetLocalizedOptions(shadow, _solarLight != null ? StationSunShadowOptions : AuthoredSunShadowOptions);
        _occlusion.SetLocalizedOptions((int)quality.Occlusion, "UI_SETTINGS_VERY_LOW", "UI_SETTINGS_LOW",
            "UI_SETTINGS_MEDIUM", "UI_SETTINGS_HIGH", "UI_SETTINGS_VERY_HIGH");
        _spray.SetLocalizedOptions((int)quality.ShoreSpray, "UI_SETTINGS_FULL_RESOLUTION", "UI_SETTINGS_HALF_RESOLUTION");
        _offshore.SetLocalizedOptions(Array.IndexOf(BeamOptions, quality.Offshore),
            "UI_SETTINGS_OFF", "UI_SETTINGS_ECONOMY", "UI_SETTINGS_HIGH");
    }

    private static int IncludeCustom<T>(List<T> values, T current)
    {
        int index = values.IndexOf(current);
        if (index != -1) return index;
        values.Add(current);
        return values.Count - 1;
    }

    private static string Percent(float scale) => UiText.Format("UI_SETTINGS_PERCENT", $"{scale * 100f:0.##}");

    private static string FogLabel(Vector2I fog) => (fog.X, fog.Y) switch
    {
        (32, 32) => UiText.Label("UI_SETTINGS_LOW"),
        (64, 64) => UiText.Label("UI_SETTINGS_MEDIUM"),
        (96, 96) => UiText.Label("UI_SETTINGS_HIGH"),
        (128, 128) => UiText.Label("UI_SETTINGS_VERY_HIGH"),
        _ => UiText.Format("UI_SETTINGS_FOG_CUSTOM", fog.X, fog.Y),
    };

    public void Write(ConfigFile state)
    {
        bool fixedRadius = _shadows.SelectedIndex == FixedRadiusOption;
        var filter = fixedRadius ? RenderQuality.FixedRadiusFilter : (ShadowFilter)_shadows.SelectedIndex;
        var mode = fixedRadius ? SolarShadowMode.FixedRadius : SolarShadowMode.Authored;
        new RenderQuality(_scales[_scale.SelectedIndex], (Viewport.Msaa)_msaa.SelectedIndex, filter,
            (OcclusionQuality)_occlusion.SelectedIndex, _fogLevels[_fog.SelectedIndex], (Surf.SprayResolution)_spray.SelectedIndex,
            BeamOptions[_offshore.SelectedIndex], mode).Write(state);
    }

    public void Apply(ConfigFile state)
    {
        var quality = Current().Read(state);
        quality.Apply(GetViewport(), _surf, _beacon, _solarLight);
    }
}
