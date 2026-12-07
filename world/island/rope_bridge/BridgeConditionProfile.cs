using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Watcher.Domain.Bridges;

[Tool]
[GlobalClass]
public partial class BridgeConditionProfile : Resource
{
    private Godot.Collections.Array<HandrailBreakSpec> _brokenHandrails = [];
    private Godot.Collections.Array<WornPlankSpec> _wornPlanks = [];
    private readonly HashSet<Resource> _observed = new();

    [Export] public Godot.Collections.Array<HandrailBreakSpec> BrokenHandrails
    {
        get => _brokenHandrails;
        set
        {
            _brokenHandrails = value ?? throw new ArgumentNullException(nameof(value));
            ObserveSpecs();
            EmitChanged();
        }
    }

    [Export] public Godot.Collections.Array<WornPlankSpec> WornPlanks
    {
        get => _wornPlanks;
        set
        {
            _wornPlanks = value ?? throw new ArgumentNullException(nameof(value));
            ObserveSpecs();
            EmitChanged();
        }
    }

    private void ObserveSpecs()
    {
        foreach (var spec in _observed) spec.Changed -= EmitChanged;
        _observed.Clear();
        Observe(BrokenHandrails);
        Observe(WornPlanks);
    }

    private void Observe(IEnumerable<Resource> specs)
    {
        foreach (var spec in specs)
            if (spec != null && _observed.Add(spec)) spec.Changed += EmitChanged;
    }

    internal BridgeCondition Compile(int bays, int planksPerBay)
    {
        ObserveSpecs();
        return BridgeCondition.Compile(bays, planksPerBay,
            BrokenHandrails.Select(s => s != null ? new HandrailBreak(s.Position, s.Side)
                : throw new ArgumentException("Handrail damage entry is missing.")),
            WornPlanks.Select(s => s != null ? new PlankAddress(s.Bay, s.Plank)
                : throw new ArgumentException("Worn plank entry is missing.")));
    }
}
