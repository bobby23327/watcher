using Godot;
using System.Collections.Generic;

internal sealed class StrandedFlotsamViews(Node3D owner, Ocean ocean)
{
    private const int Capacity = 4;
    private const float Range = 38f;
    private const float GroundRayTop = 4f;
    private const float GroundRayBottom = -2f;
    private const float TimberRadius = 0.12f;
    private const uint TerrainMask = 1;
    private const ulong GroundRetryFrames = 12;

    internal sealed class View
    {
        internal Node3D Node;
        internal ulong Id;
        internal string FocusId;
        internal float Yaw;
        internal ulong RetryAt;
        internal bool Hide()
        {
            if (Id == 0) return false;
            bool wasVisible = Node is { Visible: true };
            Node?.Hide();
            Id = 0;
            return wasVisible;
        }
    }

    private readonly List<StormDriftField.Item> _nearby = new(Capacity);
    internal View[] Views { get; } = [new(), new(), new(), new()];
    private FlotsamDrawBatch _batch;
    private bool _dirty;

    internal void Step(StormDriftField field, double now, Vector2 player, Vector2 origin)
    {
        field.GatherStranded(now, player, Range, _nearby, Capacity);
        foreach (var view in Views)
            if (view.Id != 0 && !Contains(view.Id)) _dirty |= view.Hide();
        foreach (var item in _nearby) Present(item, now, origin);
        Upload();
    }

    private bool Contains(ulong id)
    {
        foreach (var item in _nearby)
            if (item.Source.Id == id) return true;
        return false;
    }

    private void Present(StormDriftField.Item item, double now, Vector2 origin)
    {
        View slot = null;
        foreach (var view in Views)
        {
            if (view.Id == item.Source.Id) { slot = view; break; }
            if (view.Id == 0) slot ??= view;
        }
        if (slot == null || slot.Id != 0 && slot.Node is { Visible: true }) return;
        ulong frame = Engine.GetProcessFrames();
        if (slot.Id == item.Source.Id && frame < slot.RetryAt) return;
        slot.Id = item.Source.Id;
        slot.RetryAt = frame + GroundRetryFrames;
        Vector2 local = item.At(now).ChartXZ - origin;
        if (TryGround(local, out Vector3 ground)) Show(slot, item, ground);
    }

    private bool TryGround(Vector2 local, out Vector3 ground)
    {
        using var query = PhysicsRayQueryParameters3D.Create(new(local.X, GroundRayTop, local.Y),
            new(local.X, GroundRayBottom, local.Y), TerrainMask);
        using var hit = owner.GetWorld3D().DirectSpaceState.IntersectRay(query);
        ground = hit.Count == 0 ? default : hit["position"].AsVector3();
        return hit.Count != 0;
    }

    private void Show(View slot, StormDriftField.Item item, Vector3 ground)
    {
        if (slot.Node == null)
        {
            slot.Node = new() { TopLevel = true };
            owner.AddChild(slot.Node);
        }
        slot.FocusId = item.Source.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        slot.Yaw = item.Yaw;
        slot.Node.GlobalPosition = ground + Vector3.Up * TimberRadius;
        slot.Node.Show();
        _dirty = true;
    }

    private void Upload()
    {
        if (!_dirty) return;
        _batch ??= new(owner, ocean, FlotsamKind.Driftwood);
        _batch.Begin();
        foreach (var view in Views)
        {
            if (view.Node is not { Visible: true } node) continue;
            var local = node.GlobalPosition;
            var item = new FlotsamVisualItem(view.Id, FlotsamKind.Driftwood, default, 1f, view.Yaw, 1f, view.Yaw);
            _batch.Add(item, new Basis(Vector3.Up, view.Yaw), new(local.X, 0f, local.Z), 1f, new(local.Y, 1f));
        }
        _batch.Upload(0f);
        _dirty = false;
    }

    internal void Hide(View view)
    {
        _dirty |= view.Hide();
        Upload();
    }

    internal void Clear()
    {
        foreach (var view in Views) _dirty |= view.Hide();
        Upload();
    }

    internal void Rebase(Vector3 shift)
    {
        foreach (var view in Views)
        {
            if (view.Node is not { Visible: true } node) continue;
            node.GlobalPosition += shift;
        }
        _batch?.Rebase(shift);
    }
}
