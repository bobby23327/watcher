using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class LegacyWatchProps : Node3D, IVoyageBatchedScene
{
    private const float EnclosedDetailRangeMeters = 10f;
    private const float DetailMarginMeters = 2f;
    private const float MinimumDetailRangeMeters = 8f;
    private const float LabelDetailRangePerMeter = 148f;
    private const float SmallPartRangePerMeter = 48f;
    private const float MaximumSmallPartExtentMeters = 0.6f;
    private const float InstrumentLodBias = 0.16f;
    private static readonly StringName Fixture = new("fixture_id");
    private static readonly StringName Interaction = new("watcher_interaction_anchor");
    private static readonly NodePath[] InstallBranches =
    [
        new("LighthouseSite/Lighthouse"),
        new("LighthouseSite/Quarters"),
        new("Instruments/AcousticMirror"),
        new("Instruments/WeatherShelter"),
        new("Instruments/CalibrationNeedle"),
        new("Harbour/HydrophoneCantilever"),
        new("Harbour/WarningBuoy"),
        new("Harbour/DieselStation"),
        new("Harbour/SupplyJetty"),
        new("Harbour/SubmergedMooring"),
    ];
    private bool _prepared;

    [Export] public PackedScene[] DetailScenes { get; set; } = [];

    public override void _EnterTree() => PrepareFacilities();

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly()
    {
        PrepareFacilities();
        return new(this, InstallBranches, null, prepareBranch: PrepareDetails,
            splitRetiringBranch: static branch => branch is Quarters);
    }

    private void PrepareFacilities()
    {
        if (_prepared) return;
        // Clear main-station registration tags before any piece enters the tree.
        StripMainStationBindings();
        LimitInteriorRange(GetNode<Node3D>("LighthouseSite/Quarters"));
        var roomLight = GetNode<OmniLight3D>("LighthouseSite/Quarters/WatchRoom/WatchRoomBounce");
        // Every LEGACY cliff face is outside the enclosed bounce light's reach.
        roomLight.ShadowCasterMask &= ~LegacyWatchCoast.CliffShadowLayer;
        foreach (Label3D label in FindChildren("*", "Label3D", true, false))
            LimitRange(label, Math.Max(MinimumDetailRangeMeters, LabelDetailRangePerMeter * label.PixelSize * label.FontSize));
        foreach (string path in new[] { "Instruments", "Harbour" })
        {
            var branch = GetNode<Node3D>(path);
            foreach (MeshInstance3D mesh in branch.FindChildren("*", "MeshInstance3D", true, false))
                SetFixtureDetail(mesh);
        }
        _prepared = true;
    }

    internal PackedScene PreparedDetail(string path)
    {
        foreach (var scene in DetailScenes)
            if (scene.ResourcePath == path) return scene;
        throw new InvalidDataException($"LEGACY facilities are missing the prepared detail scene {path}.");
    }

    private static List<Action> PrepareDetails(Node branch)
    {
        var steps = new List<Action>();
        foreach (var node in branch.FindChildren("*", nameof(Node3D), true, false))
        {
            if (node is not StationDetailModel model) continue;
            model.DeferToVoyageAssembly();
            steps.Add(model.LoadImmediately);
        }
        return steps.Count == 0 ? null : steps;
    }

    internal static void LimitInteriorRange(Node3D root)
    {
        if (root is GeometryInstance3D detail) LimitRange(detail, EnclosedDetailRangeMeters);
        foreach (GeometryInstance3D mesh in root.FindChildren("*", "GeometryInstance3D", true, false))
            LimitRange(mesh, EnclosedDetailRangeMeters);
    }

    private static void SetFixtureDetail(MeshInstance3D mesh)
    {
        mesh.LodBias = Math.Min(mesh.LodBias, InstrumentLodBias);
        var pose = mesh.Transform;
        for (var parent = mesh.GetParent(); parent is Node3D spatial; parent = spatial.GetParent())
            pose = spatial.Transform * pose;
        float extent = (mesh.GetAabb().Size * pose.Basis.Scale.Abs()).Length();
        if (extent < MaximumSmallPartExtentMeters)
            LimitRange(mesh, Math.Max(MinimumDetailRangeMeters, SmallPartRangePerMeter * extent));
    }

    private static void LimitRange(GeometryInstance3D detail, float range)
    {
        if (detail.VisibilityRangeEnd > 0f && detail.VisibilityRangeEnd <= range) return;
        detail.VisibilityRangeEnd = range;
        detail.VisibilityRangeEndMargin = DetailMarginMeters;
    }

    private void StripMainStationBindings()
    {
        foreach (var node in FindChildren("*", "", true, false))
        {
            if (node.HasMeta(Fixture)) node.RemoveMeta(Fixture);
            if (node.IsInGroup(Interaction)) node.RemoveFromGroup(Interaction);
        }
    }
}
