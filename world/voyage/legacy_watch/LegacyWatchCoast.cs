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
    private const int ShelfMaterialsPerStep = 8;
    private static readonly Vector2I SurveySize = new(320, 320);
    private static readonly NodePath[] InstallBranches =
    [
        new("BasaltIsland/CliffCollision"),
        new("BasaltIsland/CliffShadows"),
        new("BasaltIsland/LighthouseApron"),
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
        if (_assembling) return;
        foreach (var step in PrepareMaterials()) step();
    }

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly()
    {
        _assembling = true;
        return new(this, InstallBranches, null, BakedSectionGroups, PrepareBranch, SplitRetiringBridge,
            SplitMountingBranch, PrepareMaterials());
    }

    private static bool SplitMountingBranch(Node root) => root is ChainRailing ||
        (root.GetType() == typeof(Node3D) || root is MeshInstance3D) && root.GetScript().AsGodotObject() == null;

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

    private IEnumerable<Action> PrepareMaterials()
    {
        var terrain = GetNode<Node3D>("BasaltIsland");
        ImageTexture survey = null;
        yield return () => survey = CreateSurveyTexture();
        foreach (var step in PrepareStoneMaterials(terrain, survey)) yield return step;
        foreach (var step in PrepareSediment(terrain.GetNode<MeshInstance3D>("Littoral/ContinentalShelf"))) yield return step;
        foreach (Node3D route in terrain.GetNode<Node3D>("ServiceRoutes").GetChildren())
            yield return () => LimitChainDetail(route);
        yield return () => LimitRigDetail(terrain.GetNode<Node3D>("RopeBridge/SuspensionAssembly/HandropesAndHangers"));
        yield return () => LoadHabitatMaterials(terrain.GetNode<Node3D>("CoastalHabitat"));
        yield return FinishMaterials;
    }

    private ImageTexture CreateSurveyTexture()
    {
        if (Soundings == null || Soundings.GetSize() != SurveySize || Soundings.GetFormat() != Image.Format.Rgbah)
            throw new InvalidOperationException("The original watch needs its 320 by 320 RGBAh survey.");
        return ImageTexture.CreateFromImage(Soundings);
    }

    private void LoadHabitatMaterials(Node3D habitat)
    {
        var meshes = habitat.FindChildren("*", nameof(MultiMeshInstance3D), true, false);
        using var storage = (Godot.Collections.Array)meshes;
        foreach (var child in meshes)
            _habitat.Add(RequireMaterial((MultiMeshInstance3D)child));
    }

    private void FinishMaterials()
    {
        ApplySiteFrame();
        SetNotifyTransform(true);
        _assembling = false;
    }

    private static void LimitChainDetail(Node3D route)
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

    private static void LimitRigDetail(Node3D rig)
    {
        rig.GetNode<GeometryInstance3D>("RigNear").VisibilityRangeEnd = BridgeRigDetailRangeMetres;
        rig.GetNode<GeometryInstance3D>("RigMiddle").VisibilityRangeBegin = BridgeRigDetailRangeMetres;
        var knots = rig.GetNode<GeometryInstance3D>("CloveHitches");
        knots.VisibilityRangeEnd = BridgeKnotRangeMetres;
        knots.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    private IEnumerable<Action> PrepareSediment(MeshInstance3D shelf)
    {
        _sediment = RequireMaterial(shelf);
        var sections = shelf.GetNode("Sections");
        int count = sections.GetChildCount();
        for (int first = 0; first < count; first += ShelfMaterialsPerStep)
        {
            int start = first;
            int end = Math.Min(count, start + ShelfMaterialsPerStep);
            yield return () => BindSediment(sections, start, end);
        }
    }

    private void BindSediment(Node sections, int first, int end)
    {
        for (int i = first; i < end; i++) sections.GetChild<MeshInstance3D>(i).MaterialOverride = _sediment;
    }

    private IEnumerable<Action> PrepareStoneMaterials(Node3D terrain, ImageTexture survey)
    {
        var meshes = terrain.FindChildren("*", nameof(MeshInstance3D), true, false);
        using var storage = (Godot.Collections.Array)meshes;
        foreach (MeshInstance3D mesh in meshes)
        {
            bool basalt = mesh.GetParent().IsInGroup("detail_basalt");
            if (!basalt && !mesh.IsInGroup("detail_steps") && !mesh.IsInGroup("detail_apron"))
                continue;
            var stone = RequireMaterial(mesh);
            if (basalt) _basalt.Add(stone);
            if (_stone.Add(stone)) yield return () => BindStone(stone, survey);
        }
    }

    private static void BindStone(ShaderMaterial stone, ImageTexture survey)
    {
        stone.SetShaderParameter("stone_terrain", survey);
        stone.SetShaderParameter("stone_cell_m", SurveyCellMetres);
        stone.SetShaderParameter("coastal_grid", new Vector4(1f / SurveySize.X, 1f / SurveySize.Y, 0.5f, 0.5f));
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
