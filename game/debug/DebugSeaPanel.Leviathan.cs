using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Voyage;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel
{
    private static readonly (LeviathanActionKind Action, string Label, float AimMeters, bool Broadside)[] LeviathanButtons =
    [
        (LeviathanActionKind.BreachSlam, "跃海重砸(360°巨浪)", 115f, true),
        (LeviathanActionKind.TailSlap, "巨尾拍海(定向疯狗浪)", 110f, false),
        (LeviathanActionKind.BubbleNetVortex, "气泡网抽涡", 85f, false),
        (LeviathanActionKind.SurfaceSurge, "破浪冲锋掠袭", 95f, false),
        (LeviathanActionKind.UnderHullStalk, "船底潜行(假海底)", 42f, false),
    ];

    private Label _leviathanStatus;
    private Label _leviathanFeedback;
    private CheckButton _leviathanAuto;
    private CheckButton _leviathanBypass;
    private OptionButton _leviathanCount;
    private readonly List<Button> _leviathanButtons = [];
    private SpinBox _levWaveScale;
    private SpinBox _levBreachScale;
    private SpinBox _levSprayScale;

    private static void AddLeviathanSearchEntries(List<DebugSearchEntry> entries)
    {
        entries.Add(new("LeviathanAuto", "深海巨兽自动调度", "巨兽 鲸 苍龙 leviathan breach"));
        entries.Add(new("LeviathanBypass", "无视灯塔条件（自由测试）", "巨兽 灯塔 解锁 leviathan lighthouse"));
        entries.Add(new("LeviathanClear", "清除全部巨兽与环浪", "巨兽 环浪 清除 停止"));
        for (int i = 0; i < LeviathanButtons.Length; i++)
            entries.Add(new($"LeviathanBtn{i}", LeviathanButtons[i].Label, $"巨兽 跃海 环浪 {LeviathanButtons[i].Label} leviathan"));
    }

    private void BuildLeviathanSection(VBoxContainer section)
    {
        _leviathanStatus = AddReading(section, "LeviathanStatus", wrap: true);
        _leviathanAuto = new CheckButton { Name = "LeviathanAuto", Text = "启用深海巨兽自动调度（点亮灯塔后 1→3 只）" };
        _leviathanAuto.Toggled += ToggleLeviathanAuto;
        section.AddChild(_leviathanAuto);

        _leviathanBypass = new CheckButton { Name = "LeviathanBypass", Text = "无视灯塔条件（未点灯直接调试）" };
        _leviathanBypass.Toggled += ToggleLeviathanBypass;
        section.AddChild(_leviathanBypass);

        var countRow = AddRow(section);
        countRow.AddChild(new Label { Text = "数量覆盖" });
        _leviathanCount = new OptionButton { Name = "LeviathanCount", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _leviathanCount.AddItem("按进度自动（1→3 只）", 0);
        _leviathanCount.AddItem("固定 1 只", 1);
        _leviathanCount.AddItem("固定 2 只", 2);
        _leviathanCount.AddItem("固定 3 只", 3);
        _leviathanCount.ItemSelected += SelectLeviathanCount;
        countRow.AddChild(_leviathanCount);

        var rowA = AddRow(section);
        var rowB = AddRow(section);
        var rowC = AddRow(section);
        for (int i = 0; i < LeviathanButtons.Length; i++)
        {
            var (action, label, aimMeters, broadside) = LeviathanButtons[i];
            var targetRow = i < 2 ? rowA : i < 4 ? rowB : rowC;
            var btn = AddButton(targetRow, $"LeviathanBtn{i}", label, () => SpawnLeviathanAtCamera(action, label, aimMeters, broadside));
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _leviathanButtons.Add(btn);
        }

        var clearBtn = AddButton(rowC, "LeviathanClear", "清除全部巨兽与环浪", ClearAllLeviathans);
        clearBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _leviathanButtons.Add(clearBtn);

        _levWaveScale = AddNumber(section, "LeviathanWaveScale", "环形巨浪高度倍率", "×", 2.2, 0.05);
        BindQuantity(_levWaveScale, AddSlider(section, "LeviathanWaveSlider"), actions,
            v => EditLeviathan(c => c.WaveHeightMultiplier = (float)v), v => $"环形巨浪高度倍率 {v:0.00}×");

        _levBreachScale = AddNumber(section, "LeviathanBreachScale", "跃海腾空高度倍率", "×", 1.85, 0.05);
        BindQuantity(_levBreachScale, AddSlider(section, "LeviathanBreachSlider"), actions,
            v => EditLeviathan(c => c.BreachHeightMultiplier = (float)v), v => $"跃海腾空高度倍率 {v:0.00}×");

        _levSprayScale = AddNumber(section, "LeviathanSprayScale", "水柱与飞沫倍率", "×", 2.5, 0.05);
        BindQuantity(_levSprayScale, AddSlider(section, "LeviathanSpraySlider"), actions,
            v => EditLeviathan(c => c.SprayMultiplier = (float)v), v => $"水柱与飞沫倍率 {v:0.00}×");

        _leviathanFeedback = AddReading(section, "LeviathanFeedback", variant: "DebugWarning", wrap: true);
        _leviathanFeedback.Hide();
    }

    private void ToggleLeviathanAuto(bool enabled)
    {
        if (Sea.LeviathanController is not { } ctrl) return;
        actions.Apply(enabled ? "已开启深海巨兽自动调度" : "已暂停深海巨兽自动调度", () => ctrl.AutoSpawnEnabled = enabled);
        RefreshLeviathan();
    }

    private void ToggleLeviathanBypass(bool enabled)
    {
        if (Sea.LeviathanController is not { } ctrl) return;
        actions.Apply(enabled ? "已解除灯塔激活限制" : "已恢复灯塔激活限制", () => ctrl.BypassLighthouse = enabled);
        RefreshLeviathan();
    }

    private void SelectLeviathanCount(long index)
    {
        if (Sea.LeviathanController is not { } ctrl) return;
        int id = _leviathanCount.GetItemId((int)index);
        int? forced = id > 0 ? id : null;
        string label = forced.HasValue ? $"深海巨兽数量固定为 {forced.Value} 只" : "深海巨兽数量恢复进度自动（1→3）";
        actions.Apply(label, () => ctrl.ForcedBeastCount = forced);
        RefreshLeviathan();
    }

    private void EditLeviathan(Action<LeviathanConfig> edit)
    {
        if (Sea.LeviathanController is not { } ctrl) return;
        var next = (LeviathanConfig)ctrl.Config.Duplicate(true);
        edit(next);
        ctrl.ApplyConfig(next);
        RefreshLeviathan();
    }

    private void SpawnLeviathanAtCamera(LeviathanActionKind action, string label, float aimMeters, bool broadside)
    {
        if (!actions.CanApply() || Sea.LeviathanController is not { } ctrl) return;
        _leviathanFeedback.Hide();
        if (Sea.GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ReportLeviathanFailure("当前视口没有活动镜头");
            return;
        }
        Vector3 fwd3 = -eye.GlobalBasis.Z;
        Vector2 forward = new(fwd3.X, fwd3.Z);
        if (forward.IsZeroApprox())
        {
            ReportLeviathanFailure("请将镜头朝向海面");
            return;
        }
        forward = forward.Normalized();
        Vector2 camXz = new(eye.GlobalPosition.X, eye.GlobalPosition.Z);
        Vector2 spawnPos = camXz + forward * aimMeters;
        Vector2 side = new(-forward.Y, forward.X);
        Vector2 heading = broadside ? side : -forward;
        if (!ctrl.TrySpawnActionAtWorld(action, spawnPos, heading, camXz, ignoreClearance: true, out ulong id, out string reason))
        {
            ReportLeviathanFailure(reason);
            return;
        }
        actions.Report($"已召唤{label}（#{id} · 距镜头 {aimMeters:0} m）");
        RefreshLeviathan();
    }

    private void ClearAllLeviathans()
    {
        if (!actions.CanApply() || Sea.LeviathanController is not { } ctrl) return;
        _leviathanFeedback.Hide();
        actions.Apply("已清除全部深海巨兽与环形巨浪", ctrl.ClearAll);
        RefreshLeviathan();
    }

    private void ReportLeviathanFailure(string message)
    {
        SetLabel(_leviathanFeedback, message);
        _leviathanFeedback.Show();
        actions.Report(message, failed: true);
    }

    private void RefreshLeviathan()
    {
        var ctrl = Sea.LeviathanController;
        bool ok = ctrl != null;
        _leviathanAuto.Disabled = !ok;
        _leviathanBypass.Disabled = !ok;
        _leviathanCount.Disabled = !ok;
        _levWaveScale.Editable = ok;
        _levBreachScale.Editable = ok;
        _levSprayScale.Editable = ok;
        foreach (var btn in _leviathanButtons) btn.Disabled = !ok;
        if (!ok)
        {
            SetLabel(_leviathanStatus, "深海巨兽仅在群岛航行场景启用");
            return;
        }
        SetLabel(_leviathanStatus, ctrl.FormatStatus());
        _leviathanAuto.SetPressedNoSignal(ctrl.AutoSpawnEnabled);
        _leviathanBypass.SetPressedNoSignal(ctrl.BypassLighthouse);
        int selectedId = ctrl.ForcedBeastCount ?? 0;
        for (int i = 0; i < _leviathanCount.ItemCount; i++)
            if (_leviathanCount.GetItemId(i) == selectedId) { _leviathanCount.Select(i); break; }
        SetNumber(_levWaveScale, ctrl.Config.WaveHeightMultiplier);
        SetNumber(_levBreachScale, ctrl.Config.BreachHeightMultiplier);
        SetNumber(_levSprayScale, ctrl.Config.SprayMultiplier);
    }
}
