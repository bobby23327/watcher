using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static DebugConsoleControls;
using HillProperty = OceanHillConfig.PropertyName;

internal sealed partial class DebugSeaPanel
{
    private readonly record struct HillDial(StringName Property, string Label, string Suffix = "")
    {
        internal string ControlName => $"Hill_{Property}";
    }

    private static readonly (string Title, HillDial[] Dials)[] HillDialGroups =
    [
        ("丘群形状", [
            new(HillProperty.HillCount, "水丘数量"), new(HillProperty.Heterogeneity, "尺度差异"),
            new(HillProperty.HeightScale, "丘高倍率", "×"), new(HillProperty.RadiusScale, "半径倍率", "×"),
            new(HillProperty.ValleyDepthScale, "谷深倍率", "×"), new(HillProperty.SharpnessScale, "丘顶锐度", "×"),
            new(HillProperty.DomainWarpStrength, "平面扭曲", "m")]),
        ("运动与岸线", [
            new(HillProperty.DriftSpeedScale, "漂移速度", "×"), new(HillProperty.BreathSpeedScale, "呼吸速度", "×"),
            new(HillProperty.NormalSlopeLimitDegrees, "常态最大坡度", "°"),
            new(HillProperty.StormSlopeLimitDegrees, "风暴最大坡度", "°"), new(HillProperty.CoastalFadeRadius, "近岸衰减距离", "m")]),
        ("坡面波浪", [
            new(HillProperty.WaveAmpScale, "波浪振幅", "×"), new(HillProperty.WaveSteepness, "波浪陡度", "×"),
            new(HillProperty.WaveFreqScale, "波浪频率", "×"), new(HillProperty.CrestCouplingStrength, "丘顶波浪增益"),
            new(HillProperty.NormalProjectionMix, "沿坡面法线的位移占比"), new(HillProperty.FoamThreshold, "白沫阈值")]),
        ("光影与等高线", [
            new(HillProperty.SssIntensity, "浪脊透光强度"), new(HillProperty.StylizedBanding, "坡面色阶"),
            new(HillProperty.ContourInterval, "等高线间隔", "m")])
    ];
    private readonly List<(StringName Property, SpinBox Number)> _hillDials = new();

    private void BuildHillDials(VBoxContainer section)
    {
        var ranges = DisplayedHills.GetPropertyList()
            .Where(field => (PropertyHint)field["hint"].AsInt32() == PropertyHint.Range)
            .ToDictionary(field => field["name"].AsStringName());
        foreach (var (title, dials) in HillDialGroups)
        {
            var group = DebugFoldout.AddTo(section, title).Content;
            foreach (var dial in dials) BuildHillDial(group, dial, ranges[dial.Property]);
        }
    }

    private void BuildHillDial(VBoxContainer group, HillDial dial, Godot.Collections.Dictionary field)
    {
        // Inspector and runtime editing use the same range and quantization for every authored control.
        var hint = field["hint_string"].AsString().Split(',');
        double min = double.Parse(hint[0], CultureInfo.InvariantCulture);
        double max = double.Parse(hint[1], CultureInfo.InvariantCulture);
        double step = double.Parse(hint[2], CultureInfo.InvariantCulture);
        var number = AddNumber(group, dial.ControlName, dial.Label, dial.Suffix, max, step);
        number.MinValue = min;
        var slider = AddSlider(group, dial.ControlName + "Slider");
        bool integer = (Variant.Type)field["type"].AsInt32() == Variant.Type.Int;
        BindQuantity(number, slider, actions, value => EditHills(config =>
        {
            Variant setting = integer ? Variant.From(checked((int)value)) : Variant.From((float)value);
            config.Set(dial.Property, setting);
        }), value => $"{dial.Label} {value:0.##} {dial.Suffix}".TrimEnd());
        _hillDials.Add((dial.Property, number));
    }
}
