using Godot;
using System;
using System.Collections.Generic;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;
using OcclusionQuality = Godot.RenderingServer.EnvironmentSsaoQuality;

public partial class QualitySettingsPage : GridContainer, ISettingsPage
{
    public event Action Edited;
    private readonly List<float> _scales = [0.5f, 0.67f, 0.75f, 0.85f, 1f, 1.25f];
    private readonly List<Vector2I> _fogLevels = [new(32, 32), new(64, 64), new(96, 96), new(128, 128)];
    private OptionButton _scale, _msaa, _shadows, _occlusion, _fog, _spray, _offshore;
    private Surf _surf;
    private LighthouseBeacon _beacon;

    public override void _Ready()
    {
        _scale = Bind("%RenderScale");
        _msaa = Bind("%Msaa", "关闭", "2×", "4×", "8×");
        _shadows = Bind("%SunShadows", "硬阴影", "极低", "低", "中", "高", "极高");
        _occlusion = Bind("%Occlusion", "极低", "低", "中", "高", "极高");
        _fog = Bind("%Fog", "低", "中", "高", "极高");
        _spray = Bind("%ShoreSpray");
        _spray.AddItem("全分辨率", (int)Surf.SprayResolution.Full);
        _spray.AddItem("半分辨率", (int)Surf.SprayResolution.Half);
        _offshore = Bind("%OffshoreBeam");
        _offshore.AddItem("关闭", (int)LighthouseBeacon.BeamQuality.Off);
        _offshore.AddItem("省耗（¼ 宽高）", (int)LighthouseBeacon.BeamQuality.Economy);
        _offshore.AddItem("高（½ 宽高）", (int)LighthouseBeacon.BeamQuality.High);
        foreach (float scale in _scales) _scale.AddItem(Percent(scale));
    }

    internal void BindLighting(Surf surf, LighthouseBeacon beacon)
    {
        _surf = surf ?? throw new ArgumentNullException(nameof(surf));
        _beacon = beacon ?? throw new ArgumentNullException(nameof(beacon));
    }

    private OptionButton Bind(string path, params string[] labels)
    {
        var button = GetNode<OptionButton>(path);
        foreach (string label in labels) button.AddItem(label);
        button.ItemSelected += _ => Edited?.Invoke();
        return button;
    }

    public void Capture(ConfigFile state) => RenderQuality.Current(GetViewport(), _surf, _beacon).Write(state);

    public void Edit(ConfigFile state)
    {
        var quality = RenderQuality.Current(GetViewport(), _surf, _beacon).Read(state);
        SelectChoice(_scale, _scales, quality.Scale, Percent(quality.Scale));
        SelectChoice(_fog, _fogLevels, quality.Fog, $"自定义（{quality.Fog.X} / {quality.Fog.Y}）");
        _msaa.Select((int)quality.Msaa);
        _shadows.Select((int)quality.SunShadows);
        _occlusion.Select((int)quality.Occlusion);
        _spray.Select(_spray.GetItemIndex((int)quality.ShoreSpray));
        _offshore.Select(_offshore.GetItemIndex((int)quality.Offshore));
    }

    private static void SelectChoice<T>(OptionButton button, List<T> values, T current, string customLabel)
    {
        int index = values.IndexOf(current);
        if (index == -1)
        {
            index = values.Count;
            values.Add(current);
            button.AddItem(customLabel);
        }
        button.Select(index);
    }

    private static string Percent(float scale) => $"{scale * 100f:0.##}%";

    public void Write(ConfigFile state) => new RenderQuality(
        _scales[_scale.Selected], (Viewport.Msaa)_msaa.Selected, (ShadowFilter)_shadows.Selected,
        (OcclusionQuality)_occlusion.Selected, _fogLevels[_fog.Selected], (Surf.SprayResolution)_spray.GetSelectedId(),
        (LighthouseBeacon.BeamQuality)_offshore.GetSelectedId()).Write(state);

    public void Apply(ConfigFile state)
    {
        var view = GetViewport();
        RenderQuality.Current(view, _surf, _beacon).Read(state).Apply(view, _surf, _beacon);
    }
}
