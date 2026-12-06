using Godot;
using System.Collections.Generic;
using static DebugConsoleControls;

internal sealed partial class DebugSeaPanel
{
    private const float BiolumPreviewDistanceMeters = 95f;

    private Label _biolumStatus;
    private Label _biolumFeedback;
    private CheckButton _biolumEnabled;
    private CheckButton _biolumIgnoreDaylight;
    private Button _biolumSpawnButton;
    private Button _biolumClearButton;
    private SpinBox _biolumIntensity;

    private static void AddBioluminescenceSearchEntries(List<DebugSearchEntry> entries)
    {
        entries.Add(new("BiolumEnabled", "荧光浮游带开关", "荧光 浮游 夜光 海面 bioluminescence glow"));
        entries.Add(new("BiolumIgnoreDaylight", "荧光带无视昼夜预览", "荧光 白天 预览 昼夜 bioluminescence daylight"));
        entries.Add(new("BiolumSpawnAhead", "前方生成荧光浮游带", "荧光 生成 前方 预览 bioluminescence spawn"));
        entries.Add(new("BiolumClearPinned", "恢复航线自动荧光带", "荧光 恢复 自动 清除 bioluminescence reset"));
        entries.Add(new("BiolumIntensity", "荧光浮游带亮度倍率", "荧光 亮度 强度 bioluminescence intensity"));
    }

    private void BuildBioluminescenceSection(VBoxContainer section)
    {
        _biolumStatus = AddReading(section, "BiolumStatus", wrap: true);
        _biolumEnabled = new CheckButton { Name = "BiolumEnabled", Text = "启用荧光浮游带（夜间 / 黑暴自动显现）" };
        _biolumEnabled.Toggled += ToggleBioluminescence;
        section.AddChild(_biolumEnabled);

        _biolumIgnoreDaylight = new CheckButton { Name = "BiolumIgnoreDaylight", Text = "无视昼夜（白天强制预览荧光）" };
        _biolumIgnoreDaylight.Toggled += ToggleBiolumIgnoreDaylight;
        section.AddChild(_biolumIgnoreDaylight);

        var row = AddRow(section);
        _biolumSpawnButton = AddButton(row, "BiolumSpawnAhead", "前方生成荧光带", SpawnBiolumAtCamera);
        _biolumSpawnButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _biolumClearButton = AddButton(row, "BiolumClearPinned", "恢复航线自动", ClearPinnedBiolum);
        _biolumClearButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        _biolumIntensity = AddNumber(section, "BiolumIntensity", "荧光亮度倍率", "×", 1.5, 0.05);
        BindQuantity(_biolumIntensity, AddSlider(section, "BiolumIntensitySlider"), actions,
            SetBiolumIntensity, v => $"荧光亮度倍率 {v:0.00}×");

        _biolumFeedback = AddReading(section, "BiolumFeedback", variant: "DebugWarning", wrap: true);
        _biolumFeedback.Hide();
    }

    private void ToggleBioluminescence(bool enabled)
    {
        if (Sea.BioluminescenceController is not { } ctrl) return;
        _biolumFeedback.Hide();
        actions.Apply(enabled ? "已启用荧光浮游带" : "已关闭荧光浮游带", () => ctrl.Enabled = enabled);
        RefreshBioluminescence();
    }

    private void ToggleBiolumIgnoreDaylight(bool ignore)
    {
        if (Sea.BioluminescenceController is not { } ctrl) return;
        _biolumFeedback.Hide();
        actions.Apply(ignore ? "荧光带已无视昼夜（预览）" : "荧光带已恢复跟随夜暗", () => ctrl.IgnoreDaylight = ignore);
        RefreshBioluminescence();
    }

    private void SetBiolumIntensity(double value)
    {
        if (Sea.BioluminescenceController is not { } ctrl) return;
        ctrl.IntensityScale = (float)value;
        RefreshBioluminescence();
    }

    private void SpawnBiolumAtCamera()
    {
        if (!actions.CanApply() || Sea.BioluminescenceController is not { } ctrl) return;
        _biolumFeedback.Hide();
        if (Sea.GetViewport().GetCamera3D() is not Camera3D eye)
        {
            ReportBiolumFailure("当前视口没有活动镜头");
            return;
        }
        Vector3 fwd3 = -eye.GlobalBasis.Z;
        Vector2 forward = new(fwd3.X, fwd3.Z);
        if (forward.IsZeroApprox())
        {
            ReportBiolumFailure("请将镜头朝向海面");
            return;
        }
        forward = forward.Normalized();
        Vector2 spawnPos = new Vector2(eye.GlobalPosition.X, eye.GlobalPosition.Z) + forward * BiolumPreviewDistanceMeters;
        if (!ctrl.TrySpawnAtWorld(spawnPos, forward, out string reason))
        {
            ReportBiolumFailure(reason);
            return;
        }
        actions.Report("已在前方海面生成预览荧光浮游带");
        RefreshBioluminescence();
    }

    private void ClearPinnedBiolum()
    {
        if (!actions.CanApply() || Sea.BioluminescenceController is not { } ctrl) return;
        _biolumFeedback.Hide();
        actions.Apply("已恢复北海区航线自动荧光带", ctrl.ClearPinned);
        RefreshBioluminescence();
    }

    private void ReportBiolumFailure(string message)
    {
        SetLabel(_biolumFeedback, message);
        _biolumFeedback.Show();
        actions.Report(message, failed: true);
    }

    private void RefreshBioluminescence()
    {
        var ctrl = Sea.BioluminescenceController;
        bool available = ctrl != null && !ctrl.YieldedToOffshoreEncounters;
        _biolumEnabled.Disabled = !available;
        _biolumIgnoreDaylight.Disabled = !available;
        _biolumSpawnButton.Disabled = !available;
        _biolumClearButton.Disabled = !available || !ctrl.HasPinnedBelt;
        _biolumIntensity.Editable = available;
        if (ctrl != null)
        {
            SetLabel(_biolumStatus, ctrl.FormatStatus());
            _biolumEnabled.SetPressedNoSignal(ctrl.Enabled);
            _biolumIgnoreDaylight.SetPressedNoSignal(ctrl.IgnoreDaylight);
            SetNumber(_biolumIntensity, ctrl.IntensityScale);
        }
        else
        {
            SetLabel(_biolumStatus, "荧光浮游带仅在群岛航行场景启用");
        }
    }
}
