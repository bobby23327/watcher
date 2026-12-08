using Godot;
using System.Collections.Generic;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

// Placeable 3D magnetic source for islands, caves, fixtures, vessels, or carryable props.
// Automatically registers with the scene tree's WatchStation.MagneticField and stays origin-shift safe.
[GlobalClass]
public partial class MagneticAnomalyNode : Node3D, IMagneticEmitter
{
    [Export] public MagneticSourceKind Kind { get => _kind; set => SetSource(ref _kind, value); }
    [Export] public bool Enabled { get; set; } = true;
    [Export(PropertyHint.Range, "-32,32,0.05")] public float Strength { get => _strength; set => SetSource(ref _strength, value); }
    [Export(PropertyHint.Range, "0,500,0.5,suffix:m")] public float CoreRadius { get => _coreRadius; set => SetSource(ref _coreRadius, value); }
    [Export(PropertyHint.Range, "0.5,2000,1,suffix:m")] public float OuterRadius { get => _outerRadius; set => SetSource(ref _outerRadius, value); }
    [Export(PropertyHint.Range, "0,1,0.01")] public float Turbulence { get => _turbulence; set => SetSource(ref _turbulence, value); }
    [Export(PropertyHint.Range, "0,1,0.01")] public float ElectromagneticStrength { get => _electromagnetic; set => SetSource(ref _electromagnetic, value); }
    [Export] public Vector3 Direction { get => _direction; set => SetSource(ref _direction, value); }
    [Export(PropertyHint.Range, "-12,12,0.1")] public float SpinRateRadiansPerSecond { get => _spin; set => SetSource(ref _spin, value); }
    [Export] public string StoryTag { get => _storyTag; set => SetSource(ref _storyTag, value); }

    private MagneticFieldService _boundService;
    private MagneticSourceKind _kind = MagneticSourceKind.PointAttractor;
    private float _strength = 2.4f, _coreRadius = 6f, _outerRadius = 45f;
    private float _turbulence = 0.25f, _electromagnetic = 0.20f, _spin;
    private Vector3 _direction = Vector3.Forward;
    private string _storyTag = "";
    private bool _sourceDirty = true, _visibleInTree;
    private MagneticSourceSpec _source;

    public bool IsMagneticActive => Enabled && _visibleInTree;
    internal bool IsBoundTo(MagneticFieldService service) => ReferenceEquals(_boundService, service);

    public MagneticSourceSpec GetMagneticSourceWorld()
    {
        // A helm probe can run immediately after the voyage origin moves, before queued transform notifications.
        ForceUpdateTransform();
        if (!_sourceDirty) return _source;
        _source = BuildSource(GlobalTransform);
        _sourceDirty = false;
        return _source;
    }

    private MagneticSourceSpec BuildSource(Transform3D pose)
    {
        var p = pose.Origin;
        var dir = Kind == MagneticSourceKind.DirectionalBias
            ? pose.Basis.Orthonormalized() * Direction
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

    private void SetSource<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        _sourceDirty = true;
    }

    public override void _EnterTree()
    {
        SetNotifyTransform(true);
        _sourceDirty = true;
        _visibleInTree = IsVisibleInTree();
        TryBindService();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged) _sourceDirty = true;
        if (what == NotificationVisibilityChanged) _visibleInTree = IsVisibleInTree();
    }

    public override void _Ready()
    {
        if (_boundService == null) TryBindService();
    }

    public override void _ExitTree()
    {
        _visibleInTree = false;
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
