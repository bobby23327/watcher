using Godot;
using System;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const ulong IceSampleHookId = ulong.MaxValue;
    private const float RecoveryCatchRadius = 0.26f;
    private const int RepairCapacity = 3;
    private const int BasicCondition = 60;
    private const int RepairPerPart = 25;
    private const float RecoveredObjectReach = 1.9f;
    private readonly record struct OffshoreHookContact(ulong Id, FlotsamKind Kind, Vector3 Position, Vector3 Velocity,
        CollisionObject3D Collider);
    private ulong _offshoreHookId;
    private ulong _pendingCanister;
    private MeshInstance3D _recoveredCanister;
    private MeshInstance3D _iceSample;

    private ulong ProtectedOffshoreObject() => _offshoreHookId is not (0 or IceSampleHookId) ? _offshoreHookId : _pendingCanister;

    private bool BeginOffshoreHook()
    {
        if (!OffshoreHookCandidate(out var target)) return false;
        if (!HookingSpeedAllowed(target.Velocity))
        {
            NotifyPlayer("船速过快  ·  请先减速");
            return true;
        }
        _offshoreHookId = target.Id;
        return true;
    }

    private bool OffshoreHookCandidate(out OffshoreHookContact best)
    {
        best = default;
        if (_flotsam == null) return false;
        Vector3 eye = _player.Lens.GlobalPosition;
        float distance = RingSearchReach * RingSearchReach;
        foreach (var item in _flotsam.Items)
        {
            if (item.Kind == FlotsamKind.Kelp || !ResolveOffshoreHook(item.Id, out var candidate)) continue;
            CheckOffshoreHook(candidate, eye, ref distance, ref best);
        }
        if (ResolveOffshoreHook(IceSampleHookId, out var ice)) CheckOffshoreHook(ice, eye, ref distance, ref best);
        return best.Id != 0;
    }

    private void CheckOffshoreHook(OffshoreHookContact candidate, Vector3 eye, ref float distance, ref OffshoreHookContact best)
    {
        float score = candidate.Position.DistanceSquaredTo(eye);
        if (score >= distance || !CanAimHook(candidate.Position, candidate.Collider)) return;
        best = candidate;
        distance = score;
    }

    private bool ResolveOffshoreHook(ulong id, out OffshoreHookContact target)
    {
        target = default;
        if (id == IceSampleHookId)
        {
            if (!_phenomena.TryGetIceSample(out var point, out var velocity, out var collider)) return false;
            target = new(id, default, point, velocity, collider);
            return true;
        }
        if (!_flotsam.TryGetHookTarget(id, out var contact)) return false;
        foreach (var item in _flotsam.Items)
        {
            if (item.Id != id) continue;
            target = new(id, item.Kind, contact.Position, contact.Velocity, contact.Collider);
            return item.Kind != FlotsamKind.Canister || _pendingCanister == 0;
        }
        return false;
    }

    private void StepOffshoreHook(float delta)
    {
        if (!ResolveOffshoreHook(_offshoreHookId, out var target) || !CanAimHook(target.Position, target.Collider))
        {
            CancelBoatHookAttempt();
            return;
        }
        _boatHook.Step(delta, extending: true);
        if (!_boatHook.PointingAlongSight) return;
        var pose = _boatHook.AimPose(_player.Lens.GlobalTransform);
        if (_boatHook.Throat(pose).DistanceSquaredTo(target.Position) > RecoveryCatchRadius * RecoveryCatchRadius ||
            !ClearHookRay(pose.Origin, target.Position, target.Collider)) return;
        CancelBoatHookAttempt();
        if (HookingSpeedAllowed(target.Velocity)) CommitOffshoreHook(target);
        else NotifyPlayer("回收点远离船舷  ·  请慢速重新靠近");
    }

    private void CommitOffshoreHook(OffshoreHookContact target)
    {
        if (target.Id == IceSampleHookId)
        {
            if (!_phenomena.TakeIceSample()) throw new InvalidOperationException("The caught ice sample disappeared.");
            ShowIceSample();
            NotifyPlayer("冰样已放在甲板取样位");
        }
        else if (target.Kind == FlotsamKind.Canister)
        {
            _pendingCanister = target.Id;
            HoistCanister(target.Position);
            NotifyPlayer("已提起挂筒  ·  到甲板开筒");
        }
        else RecoverRepairMaterial(target.Id, target.Kind);
    }

    private void RecoverRepairMaterial(ulong id, FlotsamKind kind)
    {
        if (_repairParts == RepairCapacity)
        {
            NotifyPlayer("修补料已满  ·  先在泊位使用船上的材料");
            return;
        }
        _flotsam.Collect(id, kind);
        _repairParts++;
        PlayOffshoreCue(OffshoreCue.Repair, _player.GlobalPosition);
        NotifyPlayer($"已收回修补料  ·  {_repairParts}/{RepairCapacity}");
    }

    private PatrolInteractionChoice OffshoreDeckChoice()
    {
        if (_flotsam == null) return default;
        if (_pendingCanister != 0 && _hoistElapsed >= HoistSeconds && Near(_recoveredCanister.GlobalPosition, RecoveredObjectReach))
            return AimAt(Kind.OpenOffshoreCanister, _recoveredCanister, _recoveredCanister.GlobalPosition, "drift-canister", "E 打开挂筒");
        if (_boat.Mooring != BoatMooring.Tied || _boat.HullCondition >= 100) return default;
        var mount = _boat.DeckExit;
        Vector3 at = mount.GlobalPosition + Vector3.Up * 0.5f;
        if (!Near(at, RecoveredObjectReach)) return default;
        string action = _boat.HullCondition < BasicCondition ? "E 基础检修" :
            _repairParts > 0 ? "E 使用修补料" : "E 检查船况";
        return AimAt(Kind.RepairOffshoreHull, mount, at, "hull-repair", $"{action}  ·  船况 {_boat.HullCondition}/100  ·  修补料 {_repairParts}/{RepairCapacity}");
    }

    private void OpenOffshoreCanister()
    {
        if (_pendingCanister == 0 || !IsAboard() || !Near(_recoveredCanister.GlobalPosition, RecoveredObjectReach))
            throw new InvalidOperationException("Opening the canister requires the hoisted canister on this deck.");
        _flotsam.Collect(_pendingCanister, FlotsamKind.Canister);
        _pendingCanister = 0;
        _canisterProgress = OffshoreCanisterProgress.ChartRecovered;
        _recoveredCanister.Hide();
        _boat.Panel.SetRecoveredChartVisible(true);
        PlayOffshoreCue(OffshoreCue.Canister, _player.GlobalPosition);
        NotifyPlayer("挂筒内的手绘补丁已夹到驾驶台海图上");
    }

    private void InspectOffshoreBuoyLocker()
    {
        _buoys.OpenLocker(TiedBuoyId);
        if (_canisterProgress == OffshoreCanisterProgress.Unfound || TiedBuoyId != OffshorePlacement.ChartBuoyId) return;
        _canisterProgress = OffshoreCanisterProgress.RecordRead;
        NotifyPlayer("前任值守员的记录  ·  东侧风暴背流会留下漂木。沿灯标回航，靠泊前再核一次测深。");
        _noticeTime = 8f;
    }

    private void RepairOffshoreHull()
    {
        if (_boat.Mooring != BoatMooring.Tied) throw new InvalidOperationException("Hull repairs require an island berth.");
        if (_boat.HullCondition < BasicCondition)
            _boat.RepairOffshoreHull(BasicCondition - _boat.HullCondition);
        else if (_boat.HullCondition < 100 && _repairParts > 0)
        {
            _boat.RepairOffshoreHull(RepairPerPart);
            _repairParts--;
        }
        else
        {
            NotifyPlayer($"船况 {_boat.HullCondition}/100  ·  可回收木料后继续修补");
            return;
        }
        PlayOffshoreCue(OffshoreCue.Repair, _player.GlobalPosition);
        NotifyPlayer($"船况 {_boat.HullCondition}/100  ·  修补料 {_repairParts}/{RepairCapacity}");
    }
}
