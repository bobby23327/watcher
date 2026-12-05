using Godot;
using System;

[GlobalClass]
public partial class VoyageBuoyAssets : Resource
{
    [Export] public PackedScene BellLight { get; set; }
    [Export] public PackedScene WhistleSpar { get; set; }
    [Export] public PackedScene MooringDrum { get; set; }
    [Export] public Shader Paint { get; set; }
    [Export] public Texture2D SaltGrain { get; set; }
    [Export] public Shader Reflector { get; set; }
    [Export] public Shader Signal { get; set; }
    [Export] public Shader Optic { get; set; }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(BellLight);
        ArgumentNullException.ThrowIfNull(WhistleSpar);
        ArgumentNullException.ThrowIfNull(MooringDrum);
        ArgumentNullException.ThrowIfNull(Paint);
        ArgumentNullException.ThrowIfNull(SaltGrain);
        ArgumentNullException.ThrowIfNull(Reflector);
        ArgumentNullException.ThrowIfNull(Signal);
        ArgumentNullException.ThrowIfNull(Optic);
    }

    internal PackedScene ModelFor(VoyageBuoyKind kind) => kind switch
    {
        VoyageBuoyKind.BellLight => BellLight,
        VoyageBuoyKind.WhistleSpar => WhistleSpar,
        VoyageBuoyKind.MooringDrum => MooringDrum,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
