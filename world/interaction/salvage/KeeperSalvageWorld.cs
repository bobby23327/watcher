using Godot;
using System;
using System.Collections.Generic;

internal sealed class KeeperSalvageWorld : IDisposable
{
    private const float ResumeDistance = 60f, FreezeDistance = 75f;
    private const float PickupReach = 1.5f, PickupFacing = .80f;
    private const float DeckContactAllowance = .06f, DeckRestSpeed = .3f;

    private sealed class Drop(KeeperItemId id, KeeperSalvageBody body)
    {
        public KeeperSalvageBody Body { get; } = body;
        public string FocusId { get; } = $"salvage/{id}";
        public KeeperSavedDrop Frozen;
    }

    private readonly PatrolPlayer _player;
    private readonly Ocean _sea;
    private readonly Node3D _root = new() { Name = "KeeperSalvage", TopLevel = true };
    private readonly Dictionary<KeeperItemId, Drop> _drops = new();
    private VoyageRuntime _voyage;
    private double _physicsClock;

    internal KeeperSalvageWorld(PatrolPlayer player, WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        _player = player;
        _sea = station.Ocean.Sea;
        station.AddChild(_root);
        _root.GlobalTransform = Transform3D.Identity;
    }

    internal void BindVoyage(VoyageRuntime voyage) => _voyage = voyage;

    internal bool TryDrop(KeeperHand hand, HandheldItem expected)
    {
        if (!_player.Hands.CanReleaseSalvage(hand, expected)) return false;
        var id = expected.VoyageItemId!.Value;
        if (_drops.ContainsKey(id)) throw new InvalidOperationException($"Duplicate salvage {id}.");
        var body = Prepare(expected);
        var pose = body.FromItemPose(expected.GetGlobalTransformInterpolated().Orthonormalized());
        if (!body.CanPlace(_player.GetWorld3D().DirectSpaceState, pose, _player.GetRid()))
        {
            body.Free();
            return false;
        }
        var velocity = _player.GetRealVelocity();
        var item = _player.Hands.ReleaseSalvage(hand, expected);
        var drop = Register(id, body, item);
        Activate(drop.Body, pose, velocity, Vector3.Zero, sleeping: false);
        return true;
    }

    internal KeeperSalvageBody Prepare(HandheldItem item) =>
        KeeperSalvageBody.Prepare(item, _player.CollisionMask);

    private Drop Register(KeeperItemId id, KeeperSalvageBody body, HandheldItem item)
    {
        var drop = new Drop(id, body);
        _drops.Add(id, drop);
        _root.AddChild(body);
        body.AddCollisionExceptionWith(_player);
        body.Receive(item);
        return drop;
    }

    internal void Restore(KeeperItemId id, KeeperSavedDrop state, KeeperSalvageBody body, HandheldItem item)
    {
        var drop = Register(id, body, item);
        var pose = Pose(state);
        if (state.BoatRelative || Near(pose.Origin, ResumeDistance)) RestoreBody(body, state, pose);
        else Freeze(drop, state);
    }

    internal void Step(float delta)
    {
        _physicsClock += delta;
        foreach (var drop in _drops.Values) StepDrop(drop);
    }

    private void StepDrop(Drop drop)
    {
        var body = drop.Body;
        if (drop.Frozen is { } frozen)
        {
            var pose = Pose(frozen);
            if (!Near(pose.Origin, ResumeDistance)) return;
            RestoreBody(body, frozen, pose);
            drop.Frozen = null;
        }
        if (!Near(body.GlobalPosition, FreezeDistance))
        {
            Freeze(drop, CaptureBody(body));
            return;
        }
        body.Observe(_sea, _physicsClock);
        body.ApplyWater();
    }

    private bool Near(Vector3 point, float range)
    {
        var horizontal = new Vector2(point.X, point.Z);
        var player = new Vector2(_player.GlobalPosition.X, _player.GlobalPosition.Z);
        if (player.DistanceSquaredTo(horizontal) <= range * range) return true;
        if (_voyage?.Boat is not { } boat) return false;
        return new Vector2(boat.GlobalPosition.X, boat.GlobalPosition.Z).DistanceSquaredTo(horizontal) <= range * range;
    }

    private static void Freeze(Drop drop, KeeperSavedDrop state)
    {
        drop.Frozen = state;
        drop.Body.PauseWater(true);
        drop.Body.Visible = false;
    }

    private void RestoreBody(KeeperSalvageBody body, KeeperSavedDrop state, Transform3D pose)
    {
        var linear = Velocity(state.LinearVelocity);
        var angular = Velocity(state.AngularVelocity);
        if (state.BoatRelative && _voyage?.Boat is { } boat)
        {
            var basis = boat.GlobalBasis.Orthonormalized();
            linear = basis * linear + PointVelocity(boat, pose.Origin);
            angular = basis * angular + boat.AngularVelocity;
        }
        Activate(body, pose, linear, angular, state.Sleeping);
    }

    private static void Activate(KeeperSalvageBody body, Transform3D pose, Vector3 linear, Vector3 angular, bool sleeping)
    {
        body.GlobalTransform = pose;
        body.PauseWater(false);
        body.Launch(new(linear.X, linear.Z));
        body.LinearVelocity = linear;
        body.AngularVelocity = angular;
        body.Sleeping = sleeping;
        body.Visible = true;
        body.ResetPhysicsInterpolation();
    }

    internal void Rebase(Vector3 shift)
    {
        foreach (var drop in _drops.Values)
        {
            if (drop.Frozen != null) continue;
            drop.Body.GlobalPosition += shift;
            drop.Body.ResetPhysicsInterpolation();
        }
    }

    internal PatrolInteractionChoice Choice(List<PatrolInteractionChoice> choices = null)
    {
        PatrolInteractionChoice best = default;
        foreach (var drop in _drops.Values)
        {
            if (drop.Frozen != null) continue;
            var choice = Aim(drop);
            if (!Reachable(choice, drop.Body)) continue;
            if (choices != null) PatrolInteraction.OfferCandidate(choices, choice);
            if (choice.Outranks(best)) best = choice;
        }
        return best;
    }

    internal bool CanTake(HandheldItem item) =>
        item.VoyageItemId is { } id && _drops.TryGetValue(id, out var drop) &&
        drop.Frozen == null && ReferenceEquals(drop.Body.Item, item) &&
        Reachable(Aim(drop), drop.Body);

    private PatrolInteractionChoice Aim(Drop drop) =>
        PatrolInteractionChoice.Aim(PatrolInteractionKind.TakeLooseItem, drop.Body.Item, drop.Body.GlobalPosition,
            _player.Lens, drop.FocusId);

    private bool Reachable(PatrolInteractionChoice choice, KeeperSalvageBody body)
    {
        var at = body.GlobalPosition;
        bool afloat = _player.CurrentMedium == SurveyWalker.Medium.Surface;
        var eye = _player.Lens.GlobalPosition;
        var reachFrom = afloat ? eye : _player.GlobalPosition.Lerp(eye, .5f);
        if (reachFrom.DistanceSquaredTo(at) > PickupReach * PickupReach || choice.Facing < PickupFacing) return false;
        if (afloat &&
            (body.FloatSupport <= 0f || _sea.MeanDepthAt(new(at.X, at.Z)) <= 0f)) return false;
        Godot.Collections.Array<Rid> excluded = [_player.GetRid()];
        using var exclusions = (Godot.Collections.Array)excluded;
        using var query = PhysicsRayQueryParameters3D.Create(eye, at, _player.CollisionMask, excluded);
        using var hit = _player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0;
    }

    internal void FinishTake(HandheldItem item)
    {
        if (item.VoyageItemId is not { } id || !_drops.TryGetValue(id, out var drop) ||
            !ReferenceEquals(drop.Body.Item, item) || ReferenceEquals(item.GetParent(), drop.Body))
            throw new InvalidOperationException("Salvage must be transferred before releasing its world body.");
        _drops.Remove(id);
        drop.Body.QueueFree();
    }

    internal IEnumerable<HandheldItem> Items()
    {
        foreach (var drop in _drops.Values) yield return drop.Body.Item;
    }

    internal IEnumerable<KeeperSavedItem> Capture()
    {
        foreach (var (id, drop) in _drops)
            yield return new(id, KeeperItemLocation.Dropped, Drop: drop.Frozen ?? CaptureBody(drop.Body));
    }

    private KeeperSavedDrop CaptureBody(KeeperSalvageBody body)
    {
        var pose = body.GlobalTransform;
        var linear = body.LinearVelocity;
        var angular = body.AngularVelocity;
        if (_voyage?.Boat is { } boat && RestsOnBoat(body, boat))
        {
            var inverse = boat.GlobalTransform.Orthonormalized().AffineInverse();
            linear = inverse.Basis * (linear - PointVelocity(boat, pose.Origin));
            angular = inverse.Basis * (angular - boat.AngularVelocity);
            pose = inverse * pose;
            return SaveBody(pose, SaveLocal(pose.Origin), linear, angular, true, body.Sleeping);
        }
        return SaveBody(pose, ChartPosition(pose.Origin), linear, angular, false, body.Sleeping);
    }

    private bool RestsOnBoat(KeeperSalvageBody body, SurveyBoat boat)
    {
        if ((body.LinearVelocity - PointVelocity(boat, body.GlobalPosition)).LengthSquared() > DeckRestSpeed * DeckRestSpeed)
            return false;
        var half = body.HalfSize;
        var basis = body.GlobalBasis;
        var reach = Mathf.Abs(basis.X.Y) * half.X + Mathf.Abs(basis.Y.Y) * half.Y + Mathf.Abs(basis.Z.Y) * half.Z;
        using var query = PhysicsRayQueryParameters3D.Create(body.GlobalPosition,
            body.GlobalPosition + Vector3.Down * (reach + DeckContactAllowance), _player.CollisionMask,
            [_player.GetRid(), body.GetRid()]);
        var hit = body.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.TryGetValue("collider", out var collider) && ReferenceEquals(collider.AsGodotObject(), boat);
    }

    private static Vector3 PointVelocity(SurveyBoat boat, Vector3 at) =>
        boat.LinearVelocity + boat.AngularVelocity.Cross(at - boat.GlobalPosition);

    private static KeeperSavedDrop SaveBody(Transform3D pose, VoyageSavePosition position,
        Vector3 linear, Vector3 angular, bool onBoat, bool sleeping)
    {
        var rotation = pose.Basis.Orthonormalized().GetRotationQuaternion();
        return new(position, new(rotation.X, rotation.Y, rotation.Z, rotation.W),
            new(linear.X, linear.Y, linear.Z), new(angular.X, angular.Y, angular.Z), onBoat, sleeping);
    }

    private Transform3D Pose(KeeperSavedDrop state)
    {
        var rotation = state.Rotation;
        var basis = new Basis(new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W).Normalized());
        if (state.BoatRelative)
        {
            var boat = _voyage?.Boat ?? throw new InvalidOperationException("Saved deck salvage requires a boat.");
            return boat.GlobalTransform.Orthonormalized() * new Transform3D(basis, Vector(state.Position));
        }
        var point = _voyage?.LocalSalvagePosition(state.Position) ?? Vector(state.Position);
        return new Transform3D(basis, point);
    }

    private VoyageSavePosition ChartPosition(Vector3 local) => _voyage?.SaveSalvagePosition(local) ?? SaveLocal(local);
    private static Vector3 Vector(VoyageSavePosition value) => new((float)value.X, value.Y, (float)value.Z);
    private static Vector3 Velocity(VoyageSaveVelocity value) => new(value.X, value.Y, value.Z);
    private static VoyageSavePosition SaveLocal(Vector3 value) => new(value.X, value.Y, value.Z);

    internal void DetachForRestore()
    {
        foreach (var drop in _drops.Values)
        {
            drop.Body.Release();
            drop.Body.QueueFree();
        }
        _drops.Clear();
    }

    public void Dispose()
    {
        _drops.Clear();
        if (GodotObject.IsInstanceValid(_root)) _root.QueueFree();
    }
}
