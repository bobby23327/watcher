using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Voyage;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel
{
    private static readonly (WhirlpoolTier Tier, string Label, float AimMeters)[] WhirlpoolButtons =
    [
        (WhirlpoolTier.Small, "生成小漩涡", 65f),
        (WhirlpoolTier.Medium, "生成中漩涡", 110f),
        (WhirlpoolTier.Large, "生成大漩涡", 180f),
        (WhirlpoolTier.ExtraLarge, "生成超大漩涡", 280f),
    ];

    private Label _whirlpoolStatus;
    private Label _whirlpoolFeedback;
    private CheckButton _whirlpoolAuto;
    private CheckButton _whirlpoolRings;
    private readonly List<Button> _whirlpoolActionButtons = [];
    private SpinBox _wpDepthScale;
    private SpinBox _wpFlowScale;
    private SpinBox _wpFoamScale;

    private static void AddWhirlpoolSearchEntries(List<DebugSearchEntry> entries)
    {
        entries.Add(new("WhirlpoolAuto", "漩涡自动生成", "海面 漩涡 随机 whirlpool maelstrom"));
        entries.Add(new("WhirlpoolRings", "漩涡范围可视化", "漩涡 调试 范围 力场 环"));
        entries.Add(new("WhirlpoolCluster", "生成漩涡群", "漩涡 群组 伴生"));
        entries.Add(new("WhirlpoolClear", "清除全部漩涡", "漩涡 清除 停止"));
        foreach (var (tier, label, _) in WhirlpoolButtons)
            entries.Add(new($"Whirlpool{tier}", label, $"漩涡 生成 {tier} whirlpool"));
    }

    private void BuildWhirlpoolSection(VBoxContainer section)
    {
        _whirlpoolStatus = AddReading(section, "WhirlpoolStatus");
        _whirlpoolAuto = new CheckButton { Name = "WhirlpoolAuto", Text = "自动随机生成" };
        _whirlpoolAuto.Toggled += ToggleWhirlpoolAuto;
        section.AddChild(_whirlpoolAuto);

        _whirlpoolRings = new CheckButton { Name = "WhirlpoolRings", Text = "显示力场与半径辅助环" };
        _whirlpoolRings.Toggled += ToggleWhirlpoolRings;
        section.AddChild(_whirlpoolRings);

        var rowA = AddRow(section);
        var rowB = AddRow(section);
        for (int i = 0; i < WhirlpoolButtons.Length; i++)
        {
            var (tier, label, aimMeters) = WhirlpoolButtons[i];
            var targetRow = i < 2 ? rowA : rowB;
            var btn = AddButton(targetRow, $"Whirlpool{tier}", label, () => SpawnWhirlpoolAtCamera(tier, label, aimMeters));
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _whirlpoolActionButtons.Add(btn);
        }

        var rowC = AddRow(section);
        var clusterBtn = AddButton(rowC, "WhirlpoolCluster", "生成漩涡群", SpawnWhirlpoolCluster);
        clusterBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _whirlpoolActionButtons.Add(clusterBtn);

        var clearBtn = AddButton(rowC, "WhirlpoolClear", "清除全部", ClearAllWhirlpools);
        clearBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _whirlpoolActionButtons.Add(clearBtn);

        _wpDepthScale = AddNumber(section, "WhirlpoolDepthScale", "漏斗深度倍率", "×", 2.0, 0.05);
        BindQuantity(_wpDepthScale, AddSlider(section, "WhirlpoolDepthSlider"), actions,
            v => EditWhirlpools(c => c.DepthMultiplier = (float)v), v => $"漩涡深度倍率 {v:0.00}×");

        _wpFlowScale = AddNumber(section, "WhirlpoolFlowScale", "旋流强度倍率", "×", 2.0, 0.05);
        BindQuantity(_wpFlowScale, AddSlider(section, "WhirlpoolFlowSlider"), actions,
            v => EditWhirlpools(c => c.FlowMultiplier = (float)v), v => $"漩涡流速倍率 {v:0.00}×");

        _wpFoamScale = AddNumber(section, "WhirlpoolFoamScale", "白沫强度倍率", "×", 2.0, 0.05);
        BindQuantity(_wpFoamScale, AddSlider(section, "WhirlpoolFoamSlider"), actions,
            v => EditWhirlpools(c => c.FoamMultiplier = (float)v), v => $"漩涡白沫倍率 {v:0.00}×");

        _whirlpoolFeedback = AddReading(section, "WhirlpoolFeedback", variant: "DebugWarning", wrap: true);
        _whirlpoolFeedback.Hide();
    }

    private void ToggleWhirlpoolAuto(bool enabled)
    {
        if (Sea.WhirlpoolController is not { } ctrl) return;
        actions.Apply(enabled ? "已开启漩涡自动生成" : "已暂停漩涡自动生成", () => ctrl.AutoSpawnEnabled = enabled);
        RefreshWhirlpools();
    }

    private void ToggleWhirlpoolRings(bool enabled)
    {
        if (Sea.WhirlpoolController is not { } ctrl) return;
        actions.Apply(enabled ? "已显示漩涡力场环" : "已隐藏漩涡力场环", () => ctrl.DebugRingsVisible = enabled);
        RefreshWhirlpools();
    }

    private void EditWhirlpools(Action<WhirlpoolConfig> edit)
    {
        if (Sea.WhirlpoolController is not { } ctrl) return;
        var next = (WhirlpoolConfig)ctrl.Config.Duplicate(true);
        edit(next);
        ctrl.ApplyConfig(next);
        RefreshWhirlpools();
    }

    private void SpawnWhirlpoolAtCamera(WhirlpoolTier tier, string label, float aimMeters)
    {
        if (!actions.CanApply() || Sea.WhirlpoolController is not { } ctrl) return;
        _whirlpoolFeedback.Hide();
        if (!TryCameraAimPoint(aimMeters, out Vector2 worldXz)) return;
        if (!ctrl.TrySpawnAtWorld(tier, worldXz, ignoreStandoff: true, out var slot, out string reason))
        {
            ReportWhirlpoolFailure(reason);
            return;
        }
        actions.Report($"已{label} · 直径 {slot.OuterRadius * 2f:0} m · 凹深 {slot.Depth:0.1} m");
        RefreshWhirlpools();
    }

    private void SpawnWhirlpoolCluster()
    {
        if (!actions.CanApply() || Sea.WhirlpoolController is not { } ctrl) return;
        _whirlpoolFeedback.Hide();
        if (!TryCameraAimPoint(190f, out Vector2 worldXz)) return;
        if (!ctrl.TrySpawnClusterAtWorld(worldXz, ignoreStandoff: true, out int count, out string reason))
        {
            ReportWhirlpoolFailure(reason);
            return;
        }
        actions.Report($"已在前方海域生成漩涡群（共 {count} 个）");
        RefreshWhirlpools();
    }

    private void ClearAllWhirlpools()
    {
        if (!actions.CanApply() || Sea.WhirlpoolController is not { } ctrl) return;
        _whirlpoolFeedback.Hide();
        actions.Apply("已清除全部海面漩涡", ctrl.ClearAll);
        RefreshWhirlpools();
    }

    private bool TryCameraAimPoint(float distanceMeters, out Vector2 worldXz)
    {
        worldXz = default;
        if (Sea.GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ReportWhirlpoolFailure("当前视口没有活动镜头");
            return false;
        }
        Vector3 forward = -eye.GlobalBasis.Z;
        Vector2 bearing = new(forward.X, forward.Z);
        if (bearing.IsZeroApprox())
        {
            ReportWhirlpoolFailure("请将镜头朝向海面");
            return false;
        }
        worldXz = new Vector2(eye.GlobalPosition.X, eye.GlobalPosition.Z) + bearing.Normalized() * distanceMeters;
        return true;
    }

    private void ReportWhirlpoolFailure(string message)
    {
        SetLabel(_whirlpoolFeedback, message);
        _whirlpoolFeedback.Show();
        actions.Report(message, failed: true);
    }

    private void RefreshWhirlpools()
    {
        var ctrl = Sea.WhirlpoolController;
        bool available = ctrl != null;
        _whirlpoolAuto.Disabled = !available;
        _whirlpoolRings.Disabled = !available;
        _wpDepthScale.Editable = available;
        _wpFlowScale.Editable = available;
        _wpFoamScale.Editable = available;
        foreach (var btn in _whirlpoolActionButtons) btn.Disabled = !available;
        if (!available)
        {
            SetLabel(_whirlpoolStatus, "漩涡仅在群岛航行场景启用");
            return;
        }
        SetLabel(_whirlpoolStatus, ctrl.FormatStatus());
        _whirlpoolAuto.SetPressedNoSignal(ctrl.AutoSpawnEnabled);
        _whirlpoolRings.SetPressedNoSignal(ctrl.DebugRingsVisible);
        SetNumber(_wpDepthScale, ctrl.Config.DepthMultiplier);
        SetNumber(_wpFlowScale, ctrl.Config.FlowMultiplier);
        SetNumber(_wpFoamScale, ctrl.Config.FoamMultiplier);
    }
}
