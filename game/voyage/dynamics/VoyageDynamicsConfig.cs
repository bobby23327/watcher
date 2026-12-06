using Godot;

[Tool, GlobalClass]
public partial class VoyageDynamicsConfig : Resource
{
    public const string DefaultResourcePath = "res://game/voyage/dynamics/voyage_dynamics.tres";

    [ExportGroup("Pluggable voyage gameplay modules")]
    [Export] public bool WaveRhythmEnabled { get; set; } = true;
    [Export] public bool RogueWavesEnabled { get; set; } = true;
    [Export] public bool LeviathanEnabled { get; set; } = true;
    [Export] public bool BioluminescenceEnabled { get; set; } = true;

    [ExportGroup("Boat physics modifiers")]
    [Export] public bool EnableBowWaveResistance { get; set; } = true;
    [Export] public bool EnablePropellerVentilation { get; set; } = true;
    [Export] public bool EnableEngineFaults { get; set; }
    [Export] public bool EnableBilgeWater { get; set; }
    [Export] public bool EnableHullDamage { get; set; }
    [Export] public bool EnablePropellerFouling { get; set; }

    [ExportGroup("Module configurations")]
    [Export] public WaveRhythmConfig WaveRhythm { get; set; }
    [Export] public RogueWaveConfig RogueWaves { get; set; }
    [Export] public LeviathanConfig Leviathan { get; set; }

    internal BoatSpeedModifiers SpeedModifiers()
    {
        BoatSpeedModifiers mask = BoatSpeedModifiers.None;
        if (EnableBowWaveResistance) mask |= BoatSpeedModifiers.BowWaveResistance;
        if (EnablePropellerVentilation) mask |= BoatSpeedModifiers.PropellerVentilation;
        if (EnableEngineFaults) mask |= BoatSpeedModifiers.EngineFaults;
        if (EnableBilgeWater) mask |= BoatSpeedModifiers.BilgeWater;
        if (EnableHullDamage) mask |= BoatSpeedModifiers.HullDamage;
        if (EnablePropellerFouling) mask |= BoatSpeedModifiers.PropellerFouling;
        return mask;
    }

    public WaveRhythmConfig ResolveWaveRhythm() =>
        WaveRhythm != null ? (WaveRhythmConfig)WaveRhythm.Duplicate(true) : WaveRhythmConfig.LoadDefault();

    public RogueWaveConfig ResolveRogueWaves() =>
        RogueWaves != null ? (RogueWaveConfig)RogueWaves.Duplicate(true) : RogueWaveConfig.LoadDefault();

    public LeviathanConfig ResolveLeviathan() =>
        Leviathan != null ? (LeviathanConfig)Leviathan.Duplicate(true) : LeviathanConfig.LoadDefault();

    public static VoyageDynamicsConfig LoadDefault()
    {
        if (ResourceLoader.Exists(DefaultResourcePath))
        {
            var loaded = ResourceLoader.Load<VoyageDynamicsConfig>(DefaultResourcePath);
            if (loaded != null) return (VoyageDynamicsConfig)loaded.Duplicate(true);
        }
        return new VoyageDynamicsConfig();
    }
}
