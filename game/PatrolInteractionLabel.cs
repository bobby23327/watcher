using Godot;
using System;
using Kind = PatrolInteractionKind;

internal static class PatrolInteractionLabel
{
    internal static string For(Kind kind, Node3D target)
    {
        if (kind == Kind.ExtractClimateData && target is EvacuationClimateInstrument instrument)
            return instrument.InteractionActionLabel();
        var action = Action(kind);
        string subject = target switch
        {
            FacilityBench bench => BenchName(bench.Test),
            HandheldItem item => item.DisplayLabel,
            _ => null,
        };
        return subject == null ? action : $"{action} · {subject}";
    }

    private static string Action(Kind kind) => kind switch
    {
        Kind.ClimbLadder => ControlText.Action(ControlCommand.Climb),
        Kind.TuneBearing => ControlText.Local("切换测向", "Switch bearing"),
        Kind.LeaveHelm => ControlText.Local("离开驾驶位", "Leave the helm"),
        Kind.PullLanternLever => ControlText.Local("合上灯室离合拉杆", "Engage lantern clutch lever"),
        Kind.ExtractClimateData => ControlText.Local("提取气象观测数据", "Extract climate station data"),
        Kind.ToggleEmergencyBreaker => ControlText.Local("合上应急旁路开关", "Close emergency bypass breaker"),
        Kind.HoldEvacTelegraph => ControlText.Local("按住发报键 (8秒)", "Hold telegraph key (8s)"),
        Kind.RetryPlacement or Kind.RetryGeometry => UiText.Label("UI_RETRY_LANDING"),
        _ => UiText.Label(ActionKey(kind)),
    };

    private static string ActionKey(Kind kind) => kind switch
    {
        Kind.TakeHelm => "UI_HELM",
        Kind.LowerAnchor => "UI_WINDLASS_LOWER",
        Kind.RaiseAnchor => "UI_WINDLASS_RAISE",
        Kind.PushDoor => "UI_PUSH_DOOR",
        Kind.OperateBench => "UI_OPERATE_BENCH",
        Kind.TakeBoatHook => "UI_TAKE_BOAT_HOOK",
        Kind.ReturnBoatHook => "UI_RETURN_BOAT_HOOK",
        Kind.OpenOffshoreCanister => "UI_OPEN_OFFSHORE_CANISTER",
        Kind.RepairOffshoreHull => "UI_REPAIR_OFFSHORE_HULL",
        Kind.ListenRadio => "UI_LISTEN_RADIO",
        Kind.RecordRadio => "UI_RECORD_RADIO",
        Kind.PryRustedBox => "UI_PRY_RUSTED_BOX",
        Kind.TakeBoxItem => "UI_TAKE_BOX_ITEM",
        Kind.TakeLooseItem or Kind.TakeStrandedFlotsam => "UI_TAKE_SALVAGE",
        Kind.PunchSaveClock => "UI_PUNCH_SAVE_CLOCK",
        Kind.RestAtCot => "UI_KEEPER_REST_AT_COT",
        Kind.TakeSupplyDrop => "UI_TAKE_SUPPLY_DROP",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static string BenchName(FacilityBench.Equipment bench) => bench switch
    {
        FacilityBench.Equipment.Diesel => ControlText.Local("柴油机", "Diesel engine"),
        FacilityBench.Equipment.SoundingLine => ControlText.Local("测深杆", "Sounding line"),
        FacilityBench.Equipment.Reflector => ControlText.Local("声镜", "Acoustic mirror"),
        FacilityBench.Equipment.Mast => ControlText.Local("校准针", "Calibration needle"),
        FacilityBench.Equipment.Recorder => ControlText.Local("记录仪", "Recorder"),
        _ => throw new ArgumentOutOfRangeException(nameof(bench), bench, null),
    };
}
