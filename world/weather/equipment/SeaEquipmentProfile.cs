using Godot;
using Watcher.Domain.Equipment;

[Tool, GlobalClass]
public partial class SeaEquipmentProfile : Resource
{
    [Export] public WatchStation.SeaState State { get; set; }
    [Export] public Vector2 Atmosphere { get; set; }
    [ExportGroup("Harbour")]
    [Export] public Vector2 RiggingBreezeAndGaleWeights { get; set; }
    [Export] public bool HarbourSalt { get; set; }
    [Export] public float ExhaustRate { get; set; } = 1;
    [ExportGroup("Instruments")]
    [Export] public Vector2 CupBreezeAndGaleWeights { get; set; }
    [Export] public CalibrationDrive Drive { get; set; }
    [Export] public bool Corona { get; set; }
    [Export] public bool MirrorSalt { get; set; }

    internal SeaEquipmentResponse Compile() => new(
        new(Weights(RiggingBreezeAndGaleWeights), HarbourSalt, ExhaustRate),
        new(Weights(CupBreezeAndGaleWeights), Drive, Corona), MirrorSalt, new(Atmosphere.X, Atmosphere.Y));

    private static WindMotion Weights(Vector2 pair) => new(pair.X, pair.Y);
}
