using Godot;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel(Weather weather, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Sea");
    private const double OffshoreRiseStep = 0.5;

    private Ocean Sea => weather.Sea;
    private SpinBox _offshoreRise;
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
        _squareSea = new CheckButton { Name = "SquareSea", Text = "方形海" };
        section.AddChild(_squareSea);
        _squareSea.Toggled += ToggleSquareSea;
    }

    private void ToggleSquareSea(bool enabled)
    {
        actions.Apply(enabled ? "已启用方形海" : "已关闭方形海", () => Sea.SetSquareSeaPreview(enabled));
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
    }

    private void Refresh()
    {
        SetNumber(_offshoreRise, weather.OffshoreRiseMeters);
        _squareSea.SetPressedNoSignal(Sea.SquareSeaPreview);
        SetLabel(_seaStatus, $"潮位 {Sea.TideLevel:0.00} m");
        RefreshHills();
        RefreshWhirlpools();
        RefreshDynamics();
        RefreshLeviathan();
        RefreshBioluminescence();
    }
}
