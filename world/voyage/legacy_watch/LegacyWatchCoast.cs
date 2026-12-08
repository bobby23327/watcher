using Godot;
using System;
using System.Collections.Generic;

public partial class LegacyWatchCoast : Node3D, IVoyageBatchedScene
{
    internal const uint CliffShadowLayer = 1u << 8;
    private const float SurveyCellMetres = 1f;
    private const float ChainLinkRangeMetres = 10f;
    private const float PowerCableRangeMetres = 24f;
    private const float BridgeRigDetailRangeMetres = 13f;
    private const float BridgeKnotRangeMetres = 9f;
    private static readonly Vector2I SurveySize = new(320, 320);
    private static readonly NodePath[] InstallBranches =
    [
        new("BasaltIsland/CliffCollision"),
        new("BasaltIsland/CliffShadows"),
        new("BasaltIsland/ServiceRoutes/North"),
        new("BasaltIsland/ServiceRoutes/West"),
        new("BasaltIsland/ServiceRoutes/East"),
        new("BasaltIsland/ServiceRoutes/South"),
        new("BasaltIsland/ServiceRoutes/Dock"),
        new("BasaltIsland/Littoral/ContinentalShelf"),
        new("BasaltIsland/Littoral/BasaltTalus"),
        new("BasaltIsland/Woodland"),
        new("BasaltIsland/BridgeApproach"),
        new("BasaltIsland/Satellite"),
        new("BasaltIsland/RopeBridge"),
        new("BasaltIsland/CoastalHabitat"),
    ];
    private static readonly NodePath[] BakedSectionGroups =
    [
        new("BasaltIsland/ColumnarBasalt"),
        new("BasaltIsland/FescueLichenAndSalt"),
        new("BasaltIsland/Littoral/ContinentalShelf/Sections"),
        new("BasaltIsland/Littoral/KelpBeds"),
        new("BasaltIsland/MeadowTurf"),
        new("BasaltIsland/Satellite/ShatteredBasalt"),
    ];
    private readonly HashSet<ShaderMaterial> _stone = [];
    private readonly HashSet<ShaderMaterial> _basalt = [];
    private readonly HashSet<ShaderMaterial> _habitat = [];
    private ShaderMaterial _sediment;
    private bool _assembling;

    [Export] public Image Soundings { get; set; }

    public override void _Ready()
    {
        if (!_assembling) InitializeMaterials();
    }

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly()
    {
        _assembling = true;
        return new(this, InstallBranches, InitializeMaterials, BakedSectionGroups, PrepareBranch, SplitRetiringBridge);
    }

    private static bool SplitRetiringBridge(Node root)
    {
        if (root is not CoastalRopeBridge bridge) return false;
        bridge.SetProcess(false);
        bridge.SetPhysicsProcess(false);
        bridge.GetNode<RopeStrain>("RopeStrain").SetPhysicsProcess(false);
        return true;
    }

    private static IEnumerable<Action> PrepareBranch(Node branch)
    {
        if (branch is not CoastalRopeBridge bridge) return null;
        var steps = bridge.BeginStreamedAssembly();
        var strain = bridge.GetNode<RopeStrain>("RopeStrain");
        var audioMode = strain.ProcessMode;
        strain.ProcessMode = ProcessModeEnum.Disabled;
        return AssembleBridge(steps, () => strain.ProcessMode = audioMode);
    }

    private static IEnumerable<Action> AssembleBridge(IEnumerable<Action> steps, Action enableAudio)
    {
        foreach (var step in steps) yield return step;
        yield return enableAudio;
    }

    internal void PopulateBakedSections()
    {
        foreach (var path in BakedSectionGroups) GetNode<VoyageBakedSections>(path).Populate();
    }

    private void InitializeMaterials()
    {
        if (Soundings == null || Soundings.GetSize() != SurveySize || Soundings.GetFormat() != Image.Format.Rgbah)
            throw new InvalidOperationException("The original watch needs its 320 by 320 RGBAh survey.");
        var terrain = GetNode<Node3D>("BasaltIsland");
        LoadStoneMaterials(terrain, ImageTexture.CreateFromImage(Soundings));
        LoadSedimentMaterial(terrain.GetNode<MeshInstance3D>("Littoral/ContinentalShelf"));
        LimitChainDetail(terrain.GetNode<Node3D>("ServiceRoutes"));
        LimitRigDetail(terrain.GetNode<Node3D>("RopeBridge/SuspensionAssembly/HandropesAndHangers"));
        foreach (var child in terrain.GetNode<Node3D>("CoastalHabitat").FindChildren("*", "MultiMeshInstance3D", true, false))
            _habitat.Add(RequireMaterial((MultiMeshInstance3D)child));
        ApplySiteFrame();
        SetNotifyTransform(true);
        _assembling = false;
    }

    private static void LimitChainDetail(Node3D routes)
    {
        foreach (Node3D route in routes.GetChildren())
        {
            var railing = route.GetNode<MeshInstance3D>("IronBollardsAndChain");
            var links = railing.GetNode<MultiMeshInstance3D>("ChainLinksNear");
            var spans = railing.GetNode<MultiMeshInstance3D>("ChainSpansMiddle");
            links.VisibilityRangeEnd = ChainLinkRangeMetres;
            spans.VisibilityRangeBegin = ChainLinkRangeMetres;
            links.CastShadow = spans.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            var cables = route.GetNode<MeshInstance3D>("PowerCables");
            cables.VisibilityRangeEnd = PowerCableRangeMetres;
            cables.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
    }

    private static void LimitRigDetail(Node3D rig)
    {
        rig.GetNode<GeometryInstance3D>("RigNear").VisibilityRangeEnd = BridgeRigDetailRangeMetres;
        rig.GetNode<GeometryInstance3D>("RigMiddle").VisibilityRangeBegin = BridgeRigDetailRangeMetres;
        var knots = rig.GetNode<GeometryInstance3D>("CloveHitches");
        knots.VisibilityRangeEnd = BridgeKnotRangeMetres;
        knots.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    private void LoadSedimentMaterial(MeshInstance3D shelf)
    {
        _sediment = RequireMaterial(shelf);
        foreach (MeshInstance3D section in shelf.GetNode("Sections").GetChildren())
            section.MaterialOverride = _sediment;
    }

    private void LoadStoneMaterials(Node3D terrain, ImageTexture survey)
    {
        foreach (MeshInstance3D mesh in terrain.FindChildren("*", "MeshInstance3D", true, false))
        {
            bool basalt = mesh.GetParent().IsInGroup("detail_basalt");
            if (!basalt && !mesh.IsInGroup("detail_steps") && !mesh.IsInGroup("detail_apron"))
                continue;
            var stone = RequireMaterial(mesh);
            if (basalt) _basalt.Add(stone);
            if (!_stone.Add(stone)) continue;
            stone.SetShaderParameter("stone_terrain", survey);
            stone.SetShaderParameter("stone_cell_m", SurveyCellMetres);
            stone.SetShaderParameter("coastal_grid", new Vector4(1f / SurveySize.X, 1f / SurveySize.Y, 0.5f, 0.5f));
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && IsInsideTree() && IsNodeReady() && !_assembling)
            ApplySiteFrame();
    }

    private void ApplySiteFrame()
    {
        var frame = GlobalTransform.AffineInverse();
        foreach (var material in _stone)
            material.SetShaderParameter("stone_coast_from_world", frame);
        foreach (var material in _basalt)
            material.SetShaderParameter("wet_coast_from_world", frame);
        foreach (var material in _habitat)
            material.SetShaderParameter("site_from_world", frame);
        _sediment.SetShaderParameter("coast_from_world", frame);
    }

    private static ShaderMaterial RequireMaterial(GeometryInstance3D mesh) =>
        mesh.MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException($"{mesh.Name} needs a site material.");
}
