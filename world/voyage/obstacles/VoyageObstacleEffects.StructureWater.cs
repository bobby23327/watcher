using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageObstacleEffects
{
    private const float StructureContactRangeMeters = 160f;
    private const float ContactTideStepMeters = 0.25f;
    private const float MaterialTideStepMeters = 0.025f;
    private readonly List<VoyageObstacleStreaming.StructureVisual> _visibleStructures = [];
    private readonly List<Node3D> _reflectionModels = [];
    private readonly List<WaterlineContact> _sectionContacts = [];
    private WaterlineContact[] _structureContour;
    private readonly Dictionary<string, TideBinding> _tideBindings = new(StringComparer.Ordinal);
    private VoyageStructureImpact _structureImpact;
    private VoyageStructureReflection _structureReflection;
    private IWaterlineSection _impactSection;
    private float _impactSectionTide = float.NaN;
    private VoyageObstacleStreaming _structureStream;
    private VoyageIslandContacts _islandContacts;
    private ShaderMaterial _structureWaterMaterial;

    private readonly record struct TideBinding(ulong Model, float Elevation);

    private void ConfigureStructureWater(VoyageObstacleStreaming stream, VoyageIslandContacts islandContacts)
    {
        _structureStream = stream ?? throw new ArgumentNullException(nameof(stream));
        _islandContacts = islandContacts ?? throw new ArgumentNullException(nameof(islandContacts));
        if (RenderingServer.GetRenderingDevice() == null) return;
        _structureWaterMaterial = _sea.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("A voyage structure requires the ocean shader material.");
    }

    private void PresentStructureWater(Camera3D camera, Vector2 chart, AirConditions air, float delta, float waveStep)
    {
        if (_structureWaterMaterial == null) return;
        _structureStream.CollectVisibleStructures(_visibleStructures);
        float mean = _sea.TideLevel + _sea.GlobalPosition.Y;
        VoyageObstacleStreaming.StructureVisual? contact = FindContactStructure(chart, mean);
        bool withinContactRange = contact?.Obstacle.DistanceTo(chart) < StructureContactRangeMeters;
        _sea.SetVoyageStructureContact(withinContactRange ? contact?.Obstacle : null);
        if (_reflectionModels.Count != 0)
        {
            _structureReflection ??= new VoyageStructureReflection { Name = "StructureReflection" };
            if (!_structureReflection.IsInsideTree()) AddChild(_structureReflection);
            _structureReflection.Present(camera, _structureWaterMaterial, mean, _reflectionModels, delta);
        }
        else _structureReflection?.Clear(_structureWaterMaterial);
        PresentWaterlineImpact(contact, camera, chart, mean, air, waveStep);
    }

    private void PresentWaterlineImpact(VoyageObstacleStreaming.StructureVisual? structure,
        Camera3D camera, Vector2 chart, float mean, AirConditions air, float waveStep)
    {
        float reach = structure?.Obstacle.DistanceTo(chart) ?? VoyageStructureImpact.SprayRangeMeters;
        var shore = _islandContacts.ForObserver(chart, mean, reach);
        if (shore != null)
        {
            var origin = _frame.LocalPosition(new Vector3(shore.Waterline.Center.X, 0f, shore.Waterline.Center.Y));
            var pose = new Transform3D(Basis.Identity, origin);
            ImpactPresenter().Present(_sea, camera, shore.Waterline.Section, pose, shore.Contacts, air, waveStep);
        }
        else if (structure is { } visible) PresentStructureImpact(visible, camera, mean, air, waveStep);
        else _structureImpact?.Clear();
    }

    private VoyageObstacleStreaming.StructureVisual? FindContactStructure(Vector2 chart, float mean)
    {
        VoyageObstacleStreaming.StructureVisual? closest = null;
        float contactRange = VoyageStructureImpact.SprayRangeMeters;
        _reflectionModels.Clear();
        foreach (var visual in _visibleStructures)
        {
            BindStructureTide(visual, mean);
            _reflectionModels.Add(visual.Model);
            float distance = visual.Obstacle.DistanceTo(chart);
            if (distance >= contactRange) continue;
            closest = visual;
            contactRange = distance;
        }
        return closest;
    }

    private void BindStructureTide(VoyageObstacleStreaming.StructureVisual visual, float mean)
    {
        float level = Mathf.Snapped(mean, MaterialTideStepMeters);
        var binding = new TideBinding(visual.Model.GetInstanceId(), level);
        string id = visual.Obstacle.Id;
        if (_tideBindings.TryGetValue(id, out var old) && old == binding) return;
        VoyageStructureImpact.PublishTide(visual.Model, level);
        _tideBindings[id] = binding;
    }

    private void PresentStructureImpact(VoyageObstacleStreaming.StructureVisual visual, Camera3D camera, float mean, AirConditions air, float waveStep)
    {
        var section = _sea.VoyageStructureWaterlineAt(visual.Obstacle).Section;
        float level = Mathf.Snapped(mean - visual.Model.GlobalPosition.Y, ContactTideStepMeters);
        if (_impactSection != section || _impactSectionTide != level) UseImpactSection(section, level);
        ImpactPresenter().Present(_sea, camera, section, visual.Model.GlobalTransform,
            _structureContour, air, waveStep, visual.Near ? visual.Model : null);
    }

    private VoyageStructureImpact ImpactPresenter()
    {
        _structureImpact ??= new VoyageStructureImpact { Name = "StructureImpact" };
        if (!_structureImpact.IsInsideTree()) AddChild(_structureImpact);
        return _structureImpact;
    }

    private void UseImpactSection(IWaterlineSection section, float level)
    {
        _impactSection = section;
        _impactSectionTide = level;
        section.CollectContacts(level, _sectionContacts);
        _structureContour = _sectionContacts.ToArray();
    }

    private void ClearWaterlineImpact()
    {
        _structureImpact?.Clear();
        _impactSection = null;
        _structureContour = null;
        _impactSectionTide = float.NaN;
    }

    public override void _ExitTree()
    {
        _islandContacts?.Release();
        if (IsInstanceValid(_sea) && _sea.IsInsideTree()) _sea.SetVoyageStructureContact(null);
        if (IsInstanceValid(_structureReflection) && IsInstanceValid(_structureWaterMaterial))
            _structureReflection.Clear(_structureWaterMaterial);
    }
}
