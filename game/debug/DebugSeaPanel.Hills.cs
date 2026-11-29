using Godot;
using System;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel
{
    private const float HillEventReachMeters = 150f;
    private const float HillEventLifeSeconds = 45f;
    private static readonly (OceanHillView Mode, string Label)[] HillViews =
    [
        (OceanHillView.Full, "完整海面"), (OceanHillView.MacroOnly, "仅宏观丘峦"),
        (OceanHillView.WavesOnly, "仅波浪"), (OceanHillView.ElevationHeatmap, "高程热力图"),
        (OceanHillView.SlopeHeatmap, "坡度热力图"), (OceanHillView.Contours, "等高线")
    ];
    private OceanHillConfig _hillDefaults;
    private OceanHillConfig DisplayedHills => Sea.HillConfig ?? (_hillDefaults ??= new OceanHillConfig());
    private Button _enableHills, _injectHill;
    private OptionButton _hillView;
    private SpinBox _hillSeed;

    private static void AddHillSearchEntries(List<DebugSearchEntry> entries)
    {
        entries.Add(new("HillView", "水丘视图", "宏观丘峦 波浪分层 高程 坡度热力图 等高线 hill"));
        entries.Add(new("HillSeed", "水丘种子", "复现 随机 seed"));
        entries.Add(new("HillReroll", "更换水丘种子", "重新生成 重随 换一片海 seed"));
        entries.Add(new("HillEvent", "临时水丘", "外海 波群 水山 事件"));
        foreach (var group in HillDialGroups)
            foreach (var dial in group.Dials)
                entries.Add(new(dial.ControlName, dial.Label, $"外海水丘 {group.Title} {dial.Property}"));
    }

    private void BuildHillSection(VBoxContainer section)
    {
        _enableHills = AddButton(section, "EnableHills", "启用外海水丘", EnableHillSurface);
        var row = AddRow(section);
        AddReading(row, "", "海面视图", "Label").SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _hillView = new OptionButton { Name = "HillView" };
        row.AddChild(_hillView);
        foreach (var (mode, label) in HillViews) _hillView.AddItem(label, (int)mode);
        _hillView.ItemSelected += SelectHillView;
        BuildHillSeed(section);
        BuildHillDials(section);
        _injectHill = AddButton(section, "HillEvent", "在镜头前生成临时水丘", InjectHill);
        _injectHill.TooltipText = $"在前方 {HillEventReachMeters:0} 米的外海生成一座水丘，随浪钟隆起、消退";
    }

    private void BuildHillSeed(VBoxContainer section)
    {
        var row = AddRow(section);
        AddReading(row, "", "种子", "Label").SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _hillSeed = Number("HillSeed", "", int.MaxValue, 1);
        _hillSeed.MinValue = int.MinValue;
        _hillSeed.CustomMinimumSize = new(140, 0);
        row.AddChild(_hillSeed);
        _hillSeed.ValueChanged += seed => SetHillSeed(checked((int)seed));
        AddButton(row, "HillReroll", "换种子", () =>
            SetHillSeed(unchecked(DisplayedHills.Seed + Random.Shared.Next(1, int.MaxValue))));
    }

    private void EnableHillSurface()
    {
        actions.Apply("已启用外海水丘", () => Sea.ApplyHillConfig(DisplayedHills));
        RefreshHills();
    }

    private void SetHillSeed(int seed) => actions.Apply($"水丘种子 {seed}", () =>
    {
        EditHills(config => config.Seed = seed);
        SetNumber(_hillSeed, seed);
    });

    private void SelectHillView(long index)
    {
        var mode = (OceanHillView)_hillView.GetItemId(checked((int)index));
        actions.Apply(_hillView.GetItemText((int)index), () => EditHills(config => config.ViewMode = mode));
    }

    private void EditHills(Action<OceanHillConfig> edit)
    {
        // The authored resource can be shared by several stations. Only publish a finished local edit.
        var config = (OceanHillConfig)DisplayedHills.Duplicate();
        edit(config);
        Sea.ApplyHillConfig(config);
    }

    private void RefreshHills()
    {
        var config = DisplayedHills;
        _enableHills.Visible = !Sea.HillFieldRunning;
        _hillView.Select(_hillView.GetItemIndex((int)config.ViewMode));
        SetNumber(_hillSeed, config.Seed);
        foreach (var (property, number) in _hillDials)
            SetNumber(number, config.Get(property).AsDouble());
        _injectHill.Disabled = !Sea.HillSurfaceActive || !Sea.CanInjectTemporaryHill || Sea.GetViewport().GetCamera3D() == null;
    }

    private void InjectHill()
    {
        if (!actions.CanApply() || !Sea.HillSurfaceActive || !Sea.CanInjectTemporaryHill) return;
        var eye = Sea.GetViewport().GetCamera3D()?.GetCameraTransform();
        if (eye == null) return;
        var forward = -eye.Value.Basis.Z;
        var bearing = new Vector2(forward.X, forward.Z);
        if (bearing.IsZeroApprox())
        {
            actions.Report("请将镜头朝向外海", failed: true);
            return;
        }
        var target = new Vector2(eye.Value.Origin.X, eye.Value.Origin.Z) + bearing.Normalized() * HillEventReachMeters;
        if (Sea.MacroCoastWeightAt(target) <= 0f)
        {
            actions.Report("目标位于近岸保护区，请瞄准外海", failed: true);
            return;
        }
        Sea.InjectTemporaryHill(target, OceanHillArchetype.Plateau, HillEventLifeSeconds);
        actions.Report($"前方 {HillEventReachMeters:0} m 已生成水丘，持续 {HillEventLifeSeconds:0} 波秒");
        RefreshHills();
    }
}
