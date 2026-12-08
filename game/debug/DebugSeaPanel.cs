using Godot;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel(Weather weather, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Sea");
    private const double OffshoreRiseStep = 0.5;

    private Ocean Sea => weather.Sea;
    private SpinBox _offshoreRise;
    private Button _autoOffshoreRise;
    private CheckButton _squareSea;
    private Label _seaStatus;

    internal static DebugPanelDefinition Register(Weather weather, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Environment, "海况", DebugPanelAccess.LiveWorld,
            SearchEntries(), body => new DebugSeaPanel(weather, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries()
    {
        var entries = new List<DebugSearchEntry>
        {
            new("OffshoreRise", "外海抬升", "海平面 离岸深度 水位"),
            new("AutoOffshoreRise", "恢复自动外海抬升", "外海抬升 自动 剧情 时间"),
            new("SquareSea", "方形海", "交叉浪 横浪 海况"),
            new("SeaStatus", "潮位", "潮汐 水位 tide")
        };
        AddHillSearchEntries(entries);
        AddWhirlpoolSearchEntries(entries);
        AddDynamicsSearchEntries(entries);
        AddLeviathanSearchEntries(entries);
        AddBioluminescenceSearchEntries(entries);
        return entries.ToArray();
    }

    private DebugPanelView Build(VBoxContainer body)
    {
        BuildSeaLevel(AddSection(body, "水位与海面"));
        BuildHillSection(AddSection(body, "外海水丘"));
        BuildWhirlpoolSection(AddSection(body, "海面漩涡"));
        BuildDynamicsSection(AddSection(body, "航行浪态与疯狗浪"));
        BuildLeviathanSection(AddSection(body, "深海巨兽"));
        BuildBioluminescenceSection(AddSection(body, "荧光浮游带"));
        return new(body, Refresh, () => Dismiss(_hillView.GetPopup()) || Dismiss(_leviathanCount.GetPopup()));
    }

    private void BuildSeaLevel(VBoxContainer section)
    {
        _seaStatus = AddReading(section, "SeaStatus");
        _offshoreRise = AddNumber(section, "OffshoreRise", "外海抬升", "m", Ocean.MaxOffshoreRiseM, OffshoreRiseStep);
        BindQuantity(_offshoreRise, AddSlider(section, "OffshoreRiseSlider"), actions,
            value => weather.SetOffshoreRise((float)value), value => $"外海抬升 {value:0.0} m");
        _autoOffshoreRise = AddButton(section, "AutoOffshoreRise", "恢复随时间自动抬升", ResetOffshoreRise);
        _squareSea = new CheckButton { Name = "SquareSea", Text = "方形海" };
        section.AddChild(_squareSea);
        _squareSea.Toggled += ToggleSquareSea;
    }

    private void ResetOffshoreRise() => actions.Apply("已恢复随时间自动外海抬升", weather.ClearOffshoreRiseOverride);

    private void ToggleSquareSea(bool enabled)
    {
        actions.Apply(enabled ? "已启用方形海" : "已关闭方形海", () => Sea.SetSquareSeaPreview(enabled));
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
    }

    private void Refresh()
    {
        SetNumber(_offshoreRise, weather.OffshoreRiseMeters);
        _autoOffshoreRise.Visible = weather.BaselineEscalation != null;
        _autoOffshoreRise.Disabled = !weather.OffshoreRiseOverridden;
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
        string riseMode = weather.OffshoreRiseOverridden ? "手动" : weather.BaselineEscalation != null ? "自动递增" : "固定";
        string riseStatus = Sea.VoyageOpenWaterEnabled
            ? $" · 外海抬升 {weather.OffshoreRiseMeters:0.0} m（坡宽 {Sea.OffshoreRiseTransitionWidthMeters:0} m · {riseMode}）"
            : "";
        SetLabel(_seaStatus, $"潮位 {Sea.TideLevel:0.00} m{riseStatus}");
        RefreshHills();
        RefreshWhirlpools();
        RefreshDynamics();
        RefreshLeviathan();
        RefreshBioluminescence();
    }
}
