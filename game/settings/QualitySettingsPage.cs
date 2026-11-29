using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;
using OcclusionQuality = Godot.RenderingServer.EnvironmentSsaoQuality;

public partial class QualitySettingsPage : GridContainer, ISettingsPage
{
    public event Action Edited;
    private static readonly LighthouseBeacon.BeamQuality[] BeamOptions =
        [LighthouseBeacon.BeamQuality.Off, LighthouseBeacon.BeamQuality.Economy, LighthouseBeacon.BeamQuality.High];
    private readonly List<float> _scales = [0.5f, 0.67f, 0.75f, 0.85f, 1f, 1.25f];
    private readonly List<Vector2I> _fogLevels = [new(32, 32), new(64, 64), new(96, 96), new(128, 128)];
    private SettingsChoice _scale, _msaa, _shadows, _occlusion, _fog, _spray, _offshore;
    private Surf _surf;
    private LighthouseSignal _beacon;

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

    internal RenderQuality Current() =>
        RenderQuality.Current(GetViewport(), _surf, _beacon);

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
        _msaa.SetOptions(["关闭", "2×", "4×", "8×"], (int)quality.Msaa);
        _shadows.SetOptions(["硬阴影", "极低", "低", "中", "高", "极高"], (int)quality.SunShadows);
        _occlusion.SetOptions(["极低", "低", "中", "高", "极高"], (int)quality.Occlusion);
        _spray.SetOptions(["全分辨率", "半分辨率"], (int)quality.ShoreSpray);
        _offshore.SetOptions(["关闭", "省耗", "高"], Array.IndexOf(BeamOptions, quality.Offshore));
    }

    private static int IncludeCustom<T>(List<T> values, T current)
    {
        int index = values.IndexOf(current);
        if (index != -1) return index;
        values.Add(current);
        return values.Count - 1;
    }

    private static string Percent(float scale) => $"{scale * 100f:0.##}%";

    private static string FogLabel(Vector2I fog) => (fog.X, fog.Y) switch
    {
        (32, 32) => "低",
        (64, 64) => "中",
        (96, 96) => "高",
        (128, 128) => "极高",
        _ => $"自定义（{fog.X} / {fog.Y}）",
    };

    public void Write(ConfigFile state) => new RenderQuality(
        _scales[_scale.SelectedIndex], (Viewport.Msaa)_msaa.SelectedIndex, (ShadowFilter)_shadows.SelectedIndex,
        (OcclusionQuality)_occlusion.SelectedIndex, _fogLevels[_fog.SelectedIndex], (Surf.SprayResolution)_spray.SelectedIndex,
        BeamOptions[_offshore.SelectedIndex]).Write(state);

    public void Apply(ConfigFile state)
    {
        var quality = Current().Read(state);
        quality.Apply(GetViewport(), _surf, _beacon);
    }
}
