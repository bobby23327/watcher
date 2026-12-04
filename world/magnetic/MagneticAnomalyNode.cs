using Godot;
using System;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

// Placeable 3D magnetic source for islands, caves, fixtures, vessels, or carryable props.
// Automatically registers with the scene tree's WatchStation.MagneticField and stays origin-shift safe.
[GlobalClass]
public partial class MagneticAnomalyNode : Node3D, IMagneticEmitter
{
    [Export] public MagneticSourceKind Kind { get; set; } = MagneticSourceKind.PointAttractor;
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "-32,32,0.05")] public float Strength { get; set; } = 2.4f;
    [Export(PropertyHint.Range, "0,500,0.5,suffix:m")] public float CoreRadius { get; set; } = 6f;
    [Export(PropertyHint.Range, "0.5,2000,1,suffix:m")] public float OuterRadius { get; set; } = 45f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float Turbulence { get; set; } = 0.25f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ElectromagneticStrength { get; set; } = 0.20f;
    [Export] public Vector3 Direction { get; set; } = Vector3.Forward;
    [Export(PropertyHint.Range, "-12,12,0.1")] public float SpinRateRadiansPerSecond { get; set; }
    [Export] public string StoryTag { get; set; } = "";

    private MagneticFieldService _boundService;

    public bool IsMagneticActive => Enabled && IsInsideTree() && IsVisibleInTree();

    public MagneticSourceSpec GetMagneticSourceWorld()
    {
        var p = GlobalPosition;
        var dir = Kind == MagneticSourceKind.DirectionalBias
            ? (GlobalBasis.Orthonormalized() * Direction)
            : Vector3.Zero;
        return new(
            Kind,
            new NumVec3(p.X, p.Y, p.Z),
            Strength,
            Mathf.Clamp(CoreRadius, 0f, OuterRadius),
            Mathf.Max(0.5f, OuterRadius),
            Mathf.Clamp(Turbulence, 0f, 1f),
            Mathf.Clamp(ElectromagneticStrength, 0f, 1f),
            new NumVec3(dir.X, dir.Y, dir.Z),
            SpinRateRadiansPerSecond,
            IsStory: !string.IsNullOrWhiteSpace(StoryTag));
    }

    public override void _EnterTree() => TryBindService();

    public override void _Ready()
    {
        if (_boundService == null) TryBindService();
    }

    public override void _ExitTree()
    {
        _boundService?.UnregisterEmitter(this);
        _boundService = null;
    }

    private void TryBindService()
    {
        var service = MagneticFieldService.ForTree(GetTree());
        if (service == null || ReferenceEquals(service, _boundService)) return;
        _boundService?.UnregisterEmitter(this);
        _boundService = service;
        _boundService.RegisterEmitter(this);
    }
}
