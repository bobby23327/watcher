using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class PatrolBoxSalvage
{
    internal KeeperVoyageState CaptureKeeper()
    {
        _scope.Flush();
        if (_boxes.Count == 0) return null;
        var box = SavedBox();
        var contents = box.Contents.Select(item => new KeeperSavedItem(IdOf(item), KeeperItemLocation.Box));
        var state = new KeeperVoyageState(box.OpenForSave,
            _player.Hands.CaptureKeeperItems().Concat(contents).Concat(_drops.Capture()).OrderBy(item => item.Id).ToArray());
        state.Validate();
        return state;
    }

    internal RestorePlan PrepareKeeper(KeeperVoyageState state)
    {
        if (state == null) return null;
        _scope.Flush();
        state.Validate();
        state = state.WithStartingTreatments();
        var box = SavedBox();
        var items = _player.Hands.OwnedKeeperItems().Concat(box.Contents).Concat(_drops.Items()).ToDictionary(IdOf);
        if (state.Items.Length != items.Count || state.Items.Any(item => !items.ContainsKey(item.Id)))
            throw new InvalidOperationException("The saved keeper equipment does not match the authored equipment.");
        var plan = new RestorePlan(this, state, box, items);
        try
        {
            plan.PrepareDrops();
            return plan;
        }
        catch (ArgumentException) { plan.Dispose(); throw; }
        catch (InvalidOperationException) { plan.Dispose(); throw; }
    }

    private RustedBox SavedBox() => _boxes.Count == 1
        ? _boxes.Single()
        : throw new InvalidOperationException("A keeper voyage requires exactly one authored salvage locker.");

    private static KeeperItemId IdOf(HandheldItem item) => item.VoyageItemId ??
        throw new InvalidOperationException($"The keeper item {item.Name} has no voyage identity.");

    internal sealed class RestorePlan(PatrolBoxSalvage owner, KeeperVoyageState state, RustedBox box,
        IReadOnlyDictionary<KeeperItemId, HandheldItem> items) : IDisposable
    {
        private readonly Dictionary<KeeperItemId, KeeperSalvageBody> _bodies = [];
        private bool _applied;

        internal void PrepareDrops()
        {
            foreach (var item in state.Items)
            {
                if (item.Drop == null) continue;
                _bodies.Add(item.Id, owner._drops.Prepare(items[item.Id]));
            }
        }

        internal void Apply()
        {
            if (_applied) throw new InvalidOperationException("The keeper restore plan has already been applied.");
            owner.Cancel();
            var hands = owner._player.Hands;
            hands.DetachKeeperItemsForRestore();
            owner._drops.DetachForRestore();
            foreach (var item in box.Contents) item.GetParent().RemoveChild(item);
            var contents = state.Items.Where(row => row.Location == KeeperItemLocation.Box).Select(row => items[row.Id]).ToArray();
            box.RestoreInventory(state.BoxOpen, contents);
            hands.RestoreKeeperItems(state.Items, items);
            foreach (var row in state.Items)
            {
                if (row.Drop == null) continue;
                owner._drops.Restore(row.Id, row.Drop, _bodies[row.Id], items[row.Id]);
            }
            _applied = true;
        }

        public void Dispose()
        {
            if (!_applied)
                foreach (var body in _bodies.Values)
                    if (GodotObject.IsInstanceValid(body) && body.GetParent() == null) body.Free();
            _bodies.Clear();
        }
    }
}
