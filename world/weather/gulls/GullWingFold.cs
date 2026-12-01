using Godot;
using System;
using System.Runtime.CompilerServices;

internal partial class GullWingFold : Node
{
    private const string ProxyName = nameof(GullWingFold);
    private static readonly StringName LibraryName = "";
    private static readonly StringName ShapeName = "FoldedWing";
    private static readonly NodePath AuthoredPath = new("SilverGull:FoldedWing");
    private static readonly NodePath ProxyPath = new($"{ProxyName}:{nameof(FoldedWing)}");
    private static readonly ConditionalWeakTable<AnimationLibrary, AnimationLibrary> RuntimeLibraries = new();
    private MeshInstance3D _mesh;
    private int _shape;
    private float _weight;

    // Equal values still dirty the renderer's morph weights, so deduplicate after the mixer blends the clips.
    [Export]
    public float FoldedWing
    {
        get => _weight;
        set
        {
            if (_weight == value) return;
            _mesh.SetBlendShapeValue(_shape, value);
            _weight = value;
        }
    }

    internal void UseMesh(Mesh geometry)
    {
        _mesh.Mesh = geometry;
        _shape = FindShape(_mesh);
        _mesh.SetBlendShapeValue(_shape, _weight);
    }

    internal static GullWingFold Install(AnimationPlayer player, Skeleton3D skeleton, MeshInstance3D mesh)
    {
        int shape = FindShape(mesh);
        var library = player.GetAnimationLibrary(LibraryName)
            ?? throw new InvalidOperationException("The gull player has no authored animation library.");
        var runtime = RuntimeLibraries.GetValue(library, CreateRuntimeLibrary);
        var proxy = new GullWingFold { Name = ProxyName, _mesh = mesh, _shape = shape,
            _weight = mesh.GetBlendShapeValue(shape) };
        skeleton.AddChild(proxy);
        player.RemoveAnimationLibrary(LibraryName);
        if (player.AddAnimationLibrary(LibraryName, runtime) != Error.Ok)
            throw new InvalidOperationException("Cannot bind the gull runtime animation library.");
        return proxy;
    }

    private static int FindShape(MeshInstance3D mesh)
    {
        int shape = mesh.FindBlendShapeByName(ShapeName);
        if (shape < 0) throw new InvalidOperationException("The gull mesh has no FoldedWing shape.");
        return shape;
    }

    private static AnimationLibrary CreateRuntimeLibrary(AnimationLibrary authored)
    {
        var runtime = new AnimationLibrary();
        foreach (var name in authored.GetAnimationList())
        {
            var clip = (Animation)authored.GetAnimation(name).Duplicate();
            RouteFoldTrack(clip);
            if (runtime.AddAnimation(name, clip) != Error.Ok)
                throw new InvalidOperationException($"Cannot bind runtime gull clip {name}.");
        }
        return runtime;
    }

    private static void RouteFoldTrack(Animation clip)
    {
        int authored = clip.FindTrack(AuthoredPath, Animation.TrackType.BlendShape);
        if (authored < 0) throw new InvalidOperationException($"Gull clip {clip.ResourceName} has no fold track.");
        int proxy = clip.AddTrack(Animation.TrackType.Value);
        clip.TrackSetPath(proxy, ProxyPath);
        clip.TrackSetEnabled(proxy, clip.TrackIsEnabled(authored));
        clip.TrackSetInterpolationType(proxy, clip.TrackGetInterpolationType(authored));
        clip.TrackSetInterpolationLoopWrap(proxy, clip.TrackGetInterpolationLoopWrap(authored));
        clip.ValueTrackSetUpdateMode(proxy, Animation.UpdateMode.Continuous);
        for (int key = 0; key < clip.TrackGetKeyCount(authored); key++)
            clip.TrackInsertKey(proxy, clip.TrackGetKeyTime(authored, key), clip.TrackGetKeyValue(authored, key),
                clip.TrackGetKeyTransition(authored, key));
        clip.RemoveTrack(authored);
    }
}
