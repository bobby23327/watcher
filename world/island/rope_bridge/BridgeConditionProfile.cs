using Godot;
using System;
using System.Linq;
using Watcher.Domain.Bridges;

[Tool]
[GlobalClass]
public partial class BridgeConditionProfile : Resource
{
    [Export] public Godot.Collections.Array<HandrailBreakSpec> BrokenHandrails { get; set; } = [];
    [Export] public Godot.Collections.Array<WornPlankSpec> WornPlanks { get; set; } = [];

    internal BridgeCondition Compile(int bays, int planksPerBay)
    {
        ArgumentNullException.ThrowIfNull(BrokenHandrails);
        ArgumentNullException.ThrowIfNull(WornPlanks);
        return BridgeCondition.Compile(bays, planksPerBay,
            BrokenHandrails.Select(s => s != null ? new HandrailBreak(s.Position, s.Side)
                : throw new ArgumentException("Handrail damage entry is missing.")),
            WornPlanks.Select(s => s != null ? new PlankAddress(s.Bay, s.Plank)
                : throw new ArgumentException("Worn plank entry is missing.")));
    }
}
