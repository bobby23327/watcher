using Godot;
using System;
using System.Linq;

[Tool]
public partial class ChainRailing : MeshInstance3D
{
    [Export] public RouteProfile Route { get; set; }
    private ChainVisualBatch _batch;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Route);
        var spans = Linework.ChainSpans(Route).ToArray();
        if (spans.Length == 0) return;
        var iron = MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("Railing requires the hardware material.");
        _batch = new ChainVisualBatch(spans);
        for (int i = 0; i < spans.Length; i++)
        {
            var chain = new RailingChain { Name = $"ChainSpan{i:D2}" };
            chain.Assemble(spans[i].Start, spans[i].End, _batch, i);
            AddChild(chain);
        }
        ProcessPhysicsPriority = 10;
        _batch.Build(this, iron, spans);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_batch is { HasPendingBends: true }) _batch.Upload();
    }
}
