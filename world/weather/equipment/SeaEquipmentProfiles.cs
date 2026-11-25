using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Watcher.Domain.Equipment;
using SeaState = WatchStation.SeaState;

[Tool, GlobalClass]
public partial class SeaEquipmentProfiles : Resource
{
    private static readonly Lazy<SeaEquipmentTable<SeaState>> Standard = new(LoadStandard);

    [Export] public Godot.Collections.Array<SeaEquipmentProfile> Profiles { get; set; } = new();

    internal static SeaEquipmentResponse For(SeaState state) => Standard.Value.For(state);

    private static SeaEquipmentTable<SeaState> LoadStandard()
    {
        const string path = "res://world/weather/equipment/sea_equipment.tres";
        var resource = GD.Load<SeaEquipmentProfiles>(path) ?? throw new InvalidOperationException($"Missing equipment profiles at {path}.");
        return resource.Compile();
    }

    internal SeaEquipmentTable<SeaState> Compile() => new(Profiles.Select(Read));

    private static KeyValuePair<SeaState, SeaEquipmentResponse> Read(SeaEquipmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new(profile.State, profile.Compile());
    }
}
