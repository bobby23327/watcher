using Godot;
using System;
using Watcher.Domain.Magnetic;
using static DebugConsoleControls;
using NumVec3 = System.Numerics.Vector3;

internal sealed class DebugMagneticPanel(WatchStation station, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Magnetic");
    private const string DebugStoryOverrideId = "debug.magnetic.story_probe";
    private const float SpawnForwardMeters = 6f;
    private const float CarriedOffsetRightMeters = -0.32f;
    private const float CarriedOffsetDownMeters = -0.22f;
    private const float CarriedOffsetForwardMeters = -0.38f;

    private Label _cameraReading, _boatReading, _summaryReading;
    private SpinBox _strength, _radius, _depth;

    internal static DebugPanelDefinition Register(WatchStation station, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Environment, "磁场", DebugPanelAccess.LiveWorld,
            SearchEntries(), body => new DebugMagneticPanel(station, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries() =>
    [
        new("MagneticCameraReading", "镜头磁场读数", "磁场 罗盘 指南针 偏角 倾角 magnetic compass"),
        new("MagneticPlaceAttractor", "前方放吸引源", "磁场 吸引 磁倾角 attractor dip"),
        new("MagneticPlaceTurbulence", "前方放狂乱区", "磁场 狂乱 打转 干扰 turbulence spin"),
        new("MagneticAttachCarried", "挂随身模拟磁物", "随身 物品 磁源 胸钩 carried emitter"),
        new("MagneticStoryProbe", "剧情接管指向测试", "剧情 磁场 接管 覆盖 story override"),
        new("MagneticClearDebug", "清除测试磁源", "磁场 清除 重置 clear magnetic"),
    ];

    private DebugPanelView Build(VBoxContainer body)
    {
        BuildReadings(AddSection(body, "实测磁场"));
        BuildControls(AddSection(body, "注入测试磁源"));
        return new(body, Refresh);
    }

    private void BuildReadings(VBoxContainer section)
    {
        _cameraReading = AddReading(section, "MagneticCameraReading", wrap: true);
        _boatReading = AddReading(section, "MagneticBoatReading", wrap: true);
        _summaryReading = AddReading(section, "MagneticSourceSummary", wrap: true);
    }

    private void BuildControls(VBoxContainer section)
    {
        _strength = AddNumber(section, "MagneticStrength", "磁源强度", "", 16.0, 0.25);
        _strength.MinValue = 0.25;
        _strength.Value = 3.2;

        _radius = AddNumber(section, "MagneticRadius", "影响半径", " m", 240.0, 2.0);
        _radius.MinValue = 2.0;
        _radius.Value = 36.0;

        _depth = AddNumber(section, "MagneticDepth", "垂直偏移(Y)", " m", 30.0, 0.5);
        _depth.MinValue = -30.0;
        _depth.Value = -4.0;

        var row1 = AddRow(section);
        AddButton(row1, "MagneticPlaceAttractor", "前方放吸引源", PlaceAttractor);
        AddButton(row1, "MagneticPlaceTurbulence", "前方放狂乱区", PlaceTurbulence);

        var row2 = AddRow(section);
        AddButton(row2, "MagneticAttachCarried", "挂随身模拟磁物", AttachCarriedAnomaly);
        AddButton(row2, "MagneticStoryProbe", "剧情指向测试", ToggleStoryProbe);

        var row3 = AddRow(section);
        AddButton(row3, "MagneticAuroraPulse", "触发极光磁暴", () =>
            actions.Apply("已触发极光地磁亚暴联动", () => station.Ocean.SetAuroraOverride(1.05f, 0.92f)));
        AddButton(row3, "MagneticClearDebug", "清除测试源", ClearAllDebug);
    }

    private void Refresh()
    {
        var field = station.MagneticField;
        var camera = station.GetViewport()?.GetCamera3D();
        if (camera != null && GodotObject.IsInstanceValid(camera))
        {
            var sample = field.SampleAtWorld(camera.GlobalPosition);
            SetLabel(_cameraReading, FormatSample("镜头/手持", sample));
        }
        else SetLabel(_cameraReading, "镜头/手持：无活动相机");

        if (field.BoatProbeWorld is { } boatPos)
            SetLabel(_boatReading, FormatSample("工作艇罗经", field.SampleAtWorld(boatPos)));
        else SetLabel(_boatReading, "工作艇罗经：未在航行中");

        SetLabel(_summaryReading,
            $"注册源 {field.EmitterCount} · 剧情覆盖 {field.StoryOverrideCount} · 调试源 {field.DebugSourceCount} · 极光亚暴 {station.Ocean.Aurora.Substorm:0.00}");
    }

    private static string FormatSample(string label, MagneticSample sample)
    {
        float bearingDeg = Mathf.RadToDeg(sample.BearingRadians);
        float dipDeg = Mathf.RadToDeg(sample.DipRadians);
        var b = sample.FieldVector;
        return $"{label}：偏角 {bearingDeg:000.0}° · 倾角 {dipDeg:+0.0;-0.0;0.0}° · 异常 {sample.AnomalyIntensity:0.00}\n"
             + $"矢量 ({b.X:0.00}, {b.Y:0.00}, {b.Z:0.00}) · 扰动 {sample.Turbulence:0.00} · 电磁 {sample.ElectromagneticInterference:0.00} · {sample.DominantKind}";
    }

    private void PlaceAttractor()
    {
        var camera = station.GetViewport()?.GetCamera3D();
        if (camera == null) { actions.Report("缺少活动相机", failed: true); return; }
        Vector3 at = camera.GlobalPosition + (-camera.GlobalBasis.Z) * SpawnForwardMeters + Vector3.Up * (float)_depth.Value;
        float radius = (float)_radius.Value;
        var spec = new MagneticSourceSpec(
            MagneticSourceKind.PointAttractor,
            MagneticFieldService.ToNum(at),
            (float)_strength.Value,
            Mathf.Min(radius * 0.28f, radius),
            radius,
            Turbulence: 0.22f,
            ElectromagneticStrength: 0.45f);
        actions.Apply($"已在前方放置吸引磁源 (Y={_depth.Value:+0.0;-0.0;0.0}m)", () =>
            station.MagneticField.AddDebugSource("Attractor", spec));
    }

    private void PlaceTurbulence()
    {
        var camera = station.GetViewport()?.GetCamera3D();
        if (camera == null) { actions.Report("缺少活动相机", failed: true); return; }
        Vector3 at = camera.GlobalPosition + (-camera.GlobalBasis.Z) * SpawnForwardMeters;
        float radius = (float)_radius.Value;
        var spec = new MagneticSourceSpec(
            MagneticSourceKind.TurbulenceZone,
            MagneticFieldService.ToNum(at),
            (float)_strength.Value,
            Mathf.Min(radius * 0.35f, radius),
            radius,
            Turbulence: 0.92f,
            ElectromagneticStrength: 0.88f,
            SpinRateRadiansPerSecond: 5.5f);
        actions.Apply("已在前方放置强扰动狂乱区", () =>
            station.MagneticField.AddDebugSource("Turbulence", spec));
    }

    private void AttachCarriedAnomaly()
    {
        var camera = station.GetViewport()?.GetCamera3D();
        if (camera == null) { actions.Report("缺少活动相机", failed: true); return; }
        var spec = new MagneticSourceSpec(
            MagneticSourceKind.PointAttractor,
            NumVec3.Zero,
            Strength: 3.4f,
            CoreRadius: 0.4f,
            OuterRadius: 2.2f,
            Turbulence: 0.18f,
            ElectromagneticStrength: 0.25f);
        var localOffset = new Vector3(CarriedOffsetRightMeters, CarriedOffsetDownMeters, CarriedOffsetForwardMeters);
        actions.Apply("已挂载随身模拟异常磁物（左胸/手持近距）", () =>
            station.MagneticField.AddDebugSource("CarriedRelic", spec, camera, localOffset));
    }

    private void ToggleStoryProbe()
    {
        if (station.MagneticField.ClearStoryOverride(DebugStoryOverrideId))
        {
            actions.Report("已清除剧情磁场指向测试");
            return;
        }
        var camera = station.GetViewport()?.GetCamera3D();
        if (camera == null) { actions.Report("缺少活动相机", failed: true); return; }
        Vector3 targetWorld = camera.GlobalPosition + camera.GlobalBasis.X * 260f;
        Vector3 targetChart = station.MagneticField.WorldToChart(targetWorld);
        var story = new MagneticStoryOverride(
            DebugStoryOverrideId,
            MagneticStoryOverrideMode.PointAtChartTarget,
            ChartX: targetChart.X,
            ChartY: targetChart.Y,
            ChartZ: targetChart.Z,
            Strength: 3.2f,
            Turbulence: 0.20f,
            ElectromagneticStrength: 0.18f,
            PersistInVoyage: false);
        actions.Apply("已启用临时剧情指向测试（右侧 260m）", () =>
            station.MagneticField.SetStoryOverride(story));
    }

    private void ClearAllDebug()
    {
        actions.Apply("已清除全部调试磁源与临时剧情测试", () =>
        {
            station.MagneticField.ClearDebugSources();
            station.MagneticField.ClearStoryOverride(DebugStoryOverrideId);
            if (station.Ocean.AuroraMode == AuroraMode.Manual) station.Ocean.ClearAuroraOverride();
        });
    }
}
