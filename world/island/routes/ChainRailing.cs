using Godot;
using System;

[Tool]
public partial class ChainRailing : MeshInstance3D
{
    [Export] public RouteProfile Route { get; set; }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Route);
        Route.Validate();
        var link = Linework.MakeChainLink();
        int spanIndex = 0;
        foreach (var (a, b) in Linework.ChainSpans(Route))
        {
            var chain = new RailingChain { Name = $"ChainSpan{spanIndex++:D2}" };
            chain.Assemble(a, b, link, MaterialOverride);
            AddChild(chain);
        }
    }
}
