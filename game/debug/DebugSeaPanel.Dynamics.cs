using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Voyage;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel
{
    private static readonly (RogueWaveTier Tier, string Label, float AimMeters, bool Lateral)[] RogueWaveButtons =
    [
        (RogueWaveTier.CrossSwell, "横袭大涌", 140f, true),
        (RogueWaveTier.FreakWave, "横袭疯狗浪", 155f, true),
        (RogueWaveTier.MonsterWall, "正面巨浪墙", 165f, false),
        (RogueWaveTier.FreakWave, "顺向追浪(骑浪)", 95f, false),
    ];

    private Label _waveRhythmStatus;
    private CheckButton _waveRhythmEnabled;
    private SpinBox _surfAccelSpin;
    private SpinBox _headSlamSpin;

    private Label _rogueWaveStatus;
    private Label _rogueWaveFeedback;
    private CheckButton _rogueWaveAuto;
    private readonly List<Button> _rogueWaveButtons = [];
    private SpinBox _rwHeightScale;
    private SpinBox _rwFoamScale;
    private SpinBox _rwSprayScale;
    private SpinBox _rwChopScale;

    private static void AddDynamicsSearchEntries(List<DebugSearchEntry> entries)
    {
        entries.Add(new("WaveRhythmEnabled", "浪面油门节奏开关", "骑浪 斜切 劈浪 油门 rhythm surf"));
        entries.Add(new("RogueWaveAuto", "疯狗浪自动生成", "疯狗浪 横袭 大涌 rogue swell"));
        entries.Add(new("RogueWaveClear", "清除全部疯狗浪", "疯狗浪 清除 停止"));
        for (int i = 0; i < RogueWaveButtons.Length; i++)
            entries.Add(new($"RogueWaveBtn{i}", RogueWaveButtons[i].Label, $"疯狗浪 大涌 生成 {RogueWaveButtons[i].Label} rogue wave"));
    }

    private void BuildDynamicsSection(VBoxContainer section)
    {
        _waveRhythmStatus = AddReading(section, "WaveRhythmStatus", wrap: true);
        _waveRhythmEnabled = new CheckButton { Name = "WaveRhythmEnabled", Text = "启用浪面油门节奏（迎浪斜切 + 顺浪骑浪加速）" };
        _waveRhythmEnabled.Toggled += ToggleWaveRhythm;
        section.AddChild(_waveRhythmEnabled);

        _surfAccelSpin = AddNumber(section, "SurfAccel", "骑浪加速度", "m/s²", 5.0, 0.1);
        BindQuantity(_surfAccelSpin, AddSlider(section, "SurfAccelSlider"), actions,
            v => EditWaveRhythm(c => c.SurfAccelerationMetersPerSecondSquared = (float)v), v => $"骑浪加速度 {v:0.0} m/s²");

        _headSlamSpin = AddNumber(section, "HeadSlamDrag", "正顶阻力惩罚", "m/s²", 8.0, 0.1);
        BindQuantity(_headSlamSpin, AddSlider(section, "HeadSlamDragSlider"), actions,
            v => EditWaveRhythm(c => c.HeadSlamDragMetersPerSecondSquared = (float)v), v => $"正顶阻力惩罚 {v:0.0} m/s²");

        _rogueWaveStatus = AddReading(section, "RogueWaveStatus", wrap: true);
        _rogueWaveAuto = new CheckButton { Name = "RogueWaveAuto", Text = "不定时自动生成横袭大涌 / 疯狗浪" };
        _rogueWaveAuto.Toggled += ToggleRogueWaveAuto;
        section.AddChild(_rogueWaveAuto);

        var rowA = AddRow(section);
        var rowB = AddRow(section);
        for (int i = 0; i < RogueWaveButtons.Length; i++)
        {
            var (tier, label, aimMeters, lateral) = RogueWaveButtons[i];
            bool following = i == 3;
            var targetRow = i < 2 ? rowA : rowB;
            var btn = AddButton(targetRow, $"RogueWaveBtn{i}", label, () => SpawnRogueWaveAtCamera(tier, label, aimMeters, lateral, following));
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _rogueWaveButtons.Add(btn);
        }

        var clearBtn = AddButton(section, "RogueWaveClear", "清除全部疯狗浪", ClearAllRogueWaves);
        _rogueWaveButtons.Add(clearBtn);

        _rwHeightScale = AddNumber(section, "RogueWaveHeightScale", "疯狗浪高倍率", "×", 2.0, 0.05);
        BindQuantity(_rwHeightScale, AddSlider(section, "RogueWaveHeightSlider"), actions,
            v => EditRogueWaves(c => c.HeightMultiplier = (float)v), v => $"疯狗浪高倍率 {v:0.00}×");

        _rwFoamScale = AddNumber(section, "RogueWaveFoamScale", "浪面白沫倍率", "×", 2.5, 0.05);
        BindQuantity(_rwFoamScale, AddSlider(section, "RogueWaveFoamSlider"), actions,
            v => EditRogueWaves(c => c.FoamMultiplier = (float)v), v => $"浪面白沫倍率 {v:0.00}×");

        _rwSprayScale = AddNumber(section, "RogueWaveSprayScale", "浪尖飞沫倍率", "×", 2.5, 0.05);
        BindQuantity(_rwSprayScale, AddSlider(section, "RogueWaveSpraySlider"), actions,
            v => EditRogueWaves(c => c.SprayMultiplier = (float)v), v => $"浪尖飞沫倍率 {v:0.00}×");

        _rwChopScale = AddNumber(section, "RogueWaveChopScale", "破碎锯齿倍率", "×", 2.0, 0.05);
        BindQuantity(_rwChopScale, AddSlider(section, "RogueWaveChopSlider"), actions,
            v => EditRogueWaves(c => c.ChopMultiplier = (float)v), v => $"破碎锯齿倍率 {v:0.00}×");

        _rogueWaveFeedback = AddReading(section, "RogueWaveFeedback", variant: "DebugWarning", wrap: true);
        _rogueWaveFeedback.Hide();
    }

    private void ToggleWaveRhythm(bool enabled)
    {
        if (Sea.WaveRhythmController is not { } ctrl) return;
        actions.Apply(enabled ? "已启用浪面油门节奏" : "已关闭浪面油门节奏", () => ctrl.Enabled = enabled);
        RefreshDynamics();
    }

    private void EditWaveRhythm(Action<WaveRhythmConfig> edit)
    {
        if (Sea.WaveRhythmController is not { } ctrl) return;
        var next = (WaveRhythmConfig)ctrl.Config.Duplicate(true);
        edit(next);
        ctrl.ApplyConfig(next);
        RefreshDynamics();
    }

    private void ToggleRogueWaveAuto(bool enabled)
    {
        if (Sea.RogueWaveController is not { } ctrl) return;
        actions.Apply(enabled ? "已开启疯狗浪自动生成" : "已暂停疯狗浪自动生成", () => ctrl.AutoSpawnEnabled = enabled);
        RefreshDynamics();
    }

    private void EditRogueWaves(Action<RogueWaveConfig> edit)
    {
        if (Sea.RogueWaveController is not { } ctrl) return;
        var next = (RogueWaveConfig)ctrl.Config.Duplicate(true);
        edit(next);
        ctrl.ApplyConfig(next);
        RefreshDynamics();
    }

    private void SpawnRogueWaveAtCamera(RogueWaveTier tier, string label, float aimMeters, bool lateral, bool following)
    {
        if (!actions.CanApply() || Sea.RogueWaveController is not { } ctrl) return;
        _rogueWaveFeedback.Hide();
        if (Sea.GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ReportRogueWaveFailure("当前视口没有活动镜头");
            return;
        }
        Vector3 fwd3 = -eye.GlobalBasis.Z;
        Vector2 forward = new(fwd3.X, fwd3.Z);
        if (forward.IsZeroApprox())
        {
            ReportRogueWaveFailure("请将镜头朝向海面");
            return;
        }
        forward = forward.Normalized();
        Vector2 camXz = new(eye.GlobalPosition.X, eye.GlobalPosition.Z);
        Vector2 spawnPos;
        Vector2 travelDir;
        if (following)
        {
            // Spawn behind the camera heading in the same direction to test down-wave surfing!
            spawnPos = camXz - forward * 48f;
            travelDir = forward;
        }
        else if (lateral)
        {
            Vector2 side = new(-forward.Y, forward.X);
            Vector2 intercept = camXz + forward * 55f;
            spawnPos = intercept + (side * 0.85f + forward * 0.52f).Normalized() * aimMeters;
            travelDir = (intercept - spawnPos).Normalized();
        }
        else
        {
            spawnPos = camXz + forward * aimMeters;
            travelDir = -forward;
        }

        if (!ctrl.TrySpawnAtWorld(tier, spawnPos, travelDir, ignoreClearance: true, out var slot, out string reason))
        {
            ReportRogueWaveFailure(reason);
            return;
        }
        actions.Report($"已生成{label} · 浪高 {slot.Height:0.1} m · 宽 {slot.HalfLength * 2f:0} m · 速 {slot.SpeedMps:0.0} m/s");
        RefreshDynamics();
    }

    private void ClearAllRogueWaves()
    {
        if (!actions.CanApply() || Sea.RogueWaveController is not { } ctrl) return;
        _rogueWaveFeedback.Hide();
        actions.Apply("已清除全部疯狗浪", ctrl.ClearAll);
        RefreshDynamics();
    }

    private void ReportRogueWaveFailure(string message)
    {
        SetLabel(_rogueWaveFeedback, message);
        _rogueWaveFeedback.Show();
        actions.Report(message, failed: true);
    }

    private void RefreshDynamics()
    {
        var wr = Sea.WaveRhythmController;
        bool wrOk = wr != null;
        _waveRhythmEnabled.Disabled = !wrOk;
        _surfAccelSpin.Editable = wrOk;
        _headSlamSpin.Editable = wrOk;
        if (wrOk)
        {
            SetLabel(_waveRhythmStatus, wr.FormatStatus());
            _waveRhythmEnabled.SetPressedNoSignal(wr.Enabled);
            SetNumber(_surfAccelSpin, wr.Config.SurfAccelerationMetersPerSecondSquared);
            SetNumber(_headSlamSpin, wr.Config.HeadSlamDragMetersPerSecondSquared);
        }
        else SetLabel(_waveRhythmStatus, "浪面节奏仅在群岛航行场景启用");

        var rw = Sea.RogueWaveController;
        bool rwOk = rw != null;
        _rogueWaveAuto.Disabled = !rwOk;
        _rwHeightScale.Editable = rwOk;
        _rwFoamScale.Editable = rwOk;
        _rwSprayScale.Editable = rwOk;
        _rwChopScale.Editable = rwOk;
        foreach (var btn in _rogueWaveButtons) btn.Disabled = !rwOk;
        if (rwOk)
        {
            SetLabel(_rogueWaveStatus, rw.FormatStatus());
            _rogueWaveAuto.SetPressedNoSignal(rw.AutoSpawnEnabled);
            SetNumber(_rwHeightScale, rw.Config.HeightMultiplier);
            SetNumber(_rwFoamScale, rw.Config.FoamMultiplier);
            SetNumber(_rwSprayScale, rw.Config.SprayMultiplier);
            SetNumber(_rwChopScale, rw.Config.ChopMultiplier);
        }
        else SetLabel(_rogueWaveStatus, "疯狗浪仅在群岛航行场景启用");
    }
}
