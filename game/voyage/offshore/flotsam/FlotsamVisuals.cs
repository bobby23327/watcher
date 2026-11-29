using Godot;
using System;

internal enum FlotsamKind { Kelp = 1, Driftwood, Container, Canister }

internal readonly record struct FlotsamVisualItem(ulong Id, FlotsamKind Kind, Vector2 ChartXZ,
    float Radius, float Yaw, float Fade, float Phase);

internal readonly record struct FlotsamHookTarget(ulong Id, Vector3 Position, Vector3 Velocity,
    CollisionObject3D Collider);

internal sealed class FlotsamVisuals
{
    internal const int Capacity = 54;
    internal const int NearCapacity = 10;
    private const float NearEnterMeters = 60f;
    private const float NearLeaveMeters = 75f;
    private const float ContainerFadeStartMeters = 480f;
    private const float ContainerFadeEndMeters = 510f;
    private const int KindCount = 4;
    private readonly Node3D _parent;
    private readonly Ocean _ocean;
    private readonly FlotsamDrawBatch[] _batches = new FlotsamDrawBatch[KindCount];
    private readonly FlotsamActor[] _actors = new FlotsamActor[NearCapacity];

    internal FlotsamVisuals(Node3D parent, Ocean ocean)
    {
        _parent = parent ?? throw new ArgumentNullException(nameof(parent));
        _ocean = ocean ?? throw new ArgumentNullException(nameof(ocean));
    }

    internal void Step(ReadOnlySpan<FlotsamVisualItem> items, Vector2 origin, Vector3 boatPosition,
        float physicsDelta, ulong protectedId = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(items.Length, Capacity);
        if (!origin.IsFinite() || !boatPosition.IsFinite() || !float.IsFinite(physicsDelta) || physicsDelta < 0f)
            throw new ArgumentOutOfRangeException(nameof(physicsDelta), "Flotsam requires a finite voyage frame and step.");

        Span<float> distances = stackalloc float[items.Length];
        MeasureDistances(items, origin + Xz(boatPosition), distances);
        Span<int> occupied = stackalloc int[items.Length];
        occupied.Fill(-1);
        KeepActors(items, distances, protectedId, occupied);
        AddActors(items, distances, protectedId, occupied);
        Draw(items, origin, physicsDelta, distances, occupied);
    }

    internal bool TryGetHookTarget(ulong id, out FlotsamHookTarget target)
    {
        foreach (var actor in _actors)
            if (actor != null && actor.Id == id && actor.Kind == FlotsamKind.Canister)
            {
                target = actor.HookTarget;
                return true;
            }
        target = default;
        return false;
    }

    internal void Rebase(Vector3 shift)
    {
        foreach (var batch in _batches) batch?.Rebase(shift);
        foreach (var actor in _actors) actor?.Rebase(shift);
    }

    internal static ArrayMesh MakeCanisterMesh() => FlotsamGeometry.Canister();

    private static void MeasureDistances(ReadOnlySpan<FlotsamVisualItem> items, Vector2 boat, Span<float> distances)
    {
        for (int index = 0; index < items.Length; index++)
        {
            var item = items[index];
            if (item.Id == 0 || !item.ChartXZ.IsFinite() || !float.IsFinite(item.Radius) || item.Radius <= 0f ||
                !float.IsFinite(item.Yaw) || !float.IsFinite(item.Phase) || item.Fade is < 0f or > 1f || !float.IsFinite(item.Fade))
                throw new ArgumentException("Flotsam items require a stable ID and finite geometry.", nameof(items));
            distances[index] = item.ChartXZ.DistanceSquaredTo(boat);
        }
    }

    private void KeepActors(ReadOnlySpan<FlotsamVisualItem> items, ReadOnlySpan<float> distances,
        ulong protectedId, Span<int> occupied)
    {
        for (int slot = 0; slot < _actors.Length; slot++)
        {
            var actor = _actors[slot];
            if (actor == null || actor.Id == 0) continue;
            int index = Find(items, actor.Id);
            if (index < 0 || (actor.Id != protectedId &&
                (distances[index] > NearLeaveMeters * NearLeaveMeters || items[index].Fade <= 0f)))
            {
                actor.Release();
                continue;
            }
            if (actor.Kind != items[index].Kind) throw new InvalidOperationException("A flotsam ID changed kind.");
            occupied[index] = slot;
        }
    }

    private void AddActors(ReadOnlySpan<FlotsamVisualItem> items, ReadOnlySpan<float> distances,
        ulong protectedId, Span<int> occupied)
    {
        int reserved = protectedId == 0 ? -1 : Find(items, protectedId);
        if (reserved >= 0 && occupied[reserved] < 0 && items[reserved].Kind == FlotsamKind.Canister)
        {
            int slot = FreeSlot();
            if (slot < 0) slot = ReleaseFarthest(distances, occupied);
            Assign(slot, items[reserved], occupied, reserved);
        }
        for (int slot = FreeSlot(); slot >= 0; slot = FreeSlot())
        {
            int index = ClosestAvailable(items, distances, occupied);
            if (index < 0) break;
            Assign(slot, items[index], occupied, index);
        }
    }

    private void Assign(int slot, FlotsamVisualItem item, Span<int> occupied, int index)
    {
        var actor = _actors[slot] ??= new FlotsamActor(_parent, slot);
        actor.Assign(item);
        occupied[index] = slot;
    }

    private int FreeSlot()
    {
        for (int slot = 0; slot < _actors.Length; slot++)
            if (_actors[slot] == null || _actors[slot].Id == 0) return slot;
        return -1;
    }

    private int ReleaseFarthest(ReadOnlySpan<float> distances, Span<int> occupied)
    {
        int farthest = -1;
        for (int index = 0; index < occupied.Length; index++)
            if (occupied[index] >= 0 && (farthest < 0 || distances[index] > distances[farthest])) farthest = index;
        if (farthest < 0) throw new InvalidOperationException("Every flotsam actor is reserved.");
        int slot = occupied[farthest];
        occupied[farthest] = -1;
        _actors[slot].Release();
        return slot;
    }

    private static int ClosestAvailable(ReadOnlySpan<FlotsamVisualItem> items, ReadOnlySpan<float> distances,
        ReadOnlySpan<int> occupied)
    {
        float closest = NearEnterMeters * NearEnterMeters;
        int selected = -1;
        for (int index = 0; index < items.Length; index++)
            if (occupied[index] < 0 && items[index].Kind != FlotsamKind.Kelp && items[index].Fade > 0f &&
                distances[index] < closest)
            {
                selected = index;
                closest = distances[index];
            }
        return selected;
    }

    private void Draw(ReadOnlySpan<FlotsamVisualItem> items, Vector2 origin, float delta,
        ReadOnlySpan<float> distances, ReadOnlySpan<int> occupied)
    {
        foreach (var batch in _batches) batch?.Begin();
        float waveTime = _ocean.VoyageWaveSeconds;
        for (int index = 0; index < items.Length; index++)
        {
            var item = items[index];
            float range = Mathf.Sqrt(distances[index]);
            float fade = item.Kind == FlotsamKind.Container
                ? item.Fade * (1f - Mathf.SmoothStep(ContainerFadeStartMeters, ContainerFadeEndMeters, range)) : item.Fade;
            var basis = FlotsamGeometry.Orientation(item.Kind, item.Yaw, item.Phase, waveTime);
            var location = item.ChartXZ - origin;
            float draft = FlotsamGeometry.Draft(item);
            var offset = new Vector3(location.X, -draft, location.Y);
            var actor = occupied[index] >= 0 ? _actors[occupied[index]] : null;
            var water = actor?.Place(item, _ocean, basis, offset, range, delta) ?? Vector2.Zero;
            if (fade > 0f) Batch(item.Kind).Add(item, basis, offset, fade, water);
        }
        foreach (var batch in _batches) batch?.Upload(waveTime);
    }

    private FlotsamDrawBatch Batch(FlotsamKind kind)
    {
        int index = (int)kind - 1;
        return _batches[index] ??= new FlotsamDrawBatch(_parent, _ocean, kind);
    }

    private static int Find(ReadOnlySpan<FlotsamVisualItem> items, ulong id)
    {
        for (int index = 0; index < items.Length; index++)
            if (items[index].Id == id) return index;
        return -1;
    }

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
}
