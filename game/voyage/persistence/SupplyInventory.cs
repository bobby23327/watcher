#nullable enable
using System;
using System.Collections.Immutable;
using System.Security.Cryptography;

internal sealed class SupplyInventory
{
    private readonly object _gate = new();
    private VoyageSupplyState _state;
    private bool _saveCardReserved;

    internal SupplyInventory(VoyageSupplyState? state, int? legacySeed)
    {
        state?.Validate();
        _state = state ?? VoyageSupplyState.Start(legacySeed ?? RandomNumberGenerator.GetInt32(int.MaxValue));
    }

    internal int RunSeed => Capture().RunSeed;
    internal int SaveCards => Count(VoyageSupplyState.SaveCardId);

    internal int Count(string itemId)
    {
        if (!VoyageSupplyState.IsKnownItem(itemId)) throw new ArgumentException("Unknown voyage item.", nameof(itemId));
        lock (_gate) return _state.Count(itemId);
    }

    internal VoyageSupplyState Capture()
    {
        lock (_gate) return _state;
    }

    internal void Restore(VoyageSupplyState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        lock (_gate)
        {
            if (_saveCardReserved) throw new InvalidOperationException("Settle the pending punch before restoring supplies.");
            _state = state;
        }
    }

    internal SupplyBoxState ReadBox(string sourceId)
    {
        RequireValidSource(sourceId);
        lock (_gate) return _state.Boxes.GetValueOrDefault(sourceId);
    }

    internal void RecordBox(string sourceId, SupplyBoxState state)
    {
        RequireValidSource(sourceId);
        if (!state.IsValid || state.DropStatus == SupplyDropStatus.Claimed)
            throw new ArgumentException("Invalid crate damage or drop resolution.", nameof(state));
        lock (_gate)
        {
            var previous = _state.Boxes.GetValueOrDefault(sourceId);
            if (state.Damage != previous.Damage + 1)
                throw new InvalidOperationException($"Supply crate '{sourceId}' must advance one damage stage at a time.");
            _state = _state with { Boxes = _state.Boxes.SetItem(sourceId, state) };
        }
    }

    internal bool TryClaimBoxDrop(string sourceId)
    {
        RequireValidSource(sourceId);
        lock (_gate)
        {
            var box = _state.Boxes.GetValueOrDefault(sourceId);
            if (box.DropStatus != SupplyDropStatus.Available) return false;
            var itemId = box.ItemId!;
            _state = _state with
            {
                Boxes = _state.Boxes.SetItem(sourceId, box with { DropStatus = SupplyDropStatus.Claimed }),
                Items = _state.Items.SetItem(itemId, _state.Count(itemId) + 1),
            };
            return true;
        }
    }

    internal bool TrySaveWithCard(Action<VoyageSupplyState> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        var snapshot = ReserveSaveCard();
        if (snapshot == null) return false;
        bool committed = false;
        try
        {
            write(snapshot);
            committed = true;
            return true;
        }
        finally { SettleSaveCard(committed); }
    }

    internal VoyageSupplyState? ReserveSaveCard()
    {
        lock (_gate)
        {
            if (_saveCardReserved) throw new InvalidOperationException("A save card is already reserved.");
            if (_state.Count(VoyageSupplyState.SaveCardId) == 0) return null;
            _saveCardReserved = true;
            return SpendSaveCard(_state);
        }
    }

    internal void SettleSaveCard(bool committed)
    {
        lock (_gate)
        {
            if (!_saveCardReserved) throw new InvalidOperationException("There is no reserved save card to settle.");
            if (committed) _state = SpendSaveCard(_state);
            _saveCardReserved = false;
        }
    }

    private static VoyageSupplyState SpendSaveCard(VoyageSupplyState state)
    {
        const string card = VoyageSupplyState.SaveCardId;
        int count = state.Count(card);
        return state with { Items = count == 1 ? state.Items.Remove(card) : state.Items.SetItem(card, count - 1) };
    }

    private static void RequireValidSource(string sourceId)
    {
        if (!VoyageSupplyState.IsValidSourceId(sourceId))
            throw new ArgumentException("A supply source requires a stable lowercase ASCII identifier.", nameof(sourceId));
    }
}
