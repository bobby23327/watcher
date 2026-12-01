using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed partial class VoyageObstacleEffects
{
    private const float ImpactRangeMeters = 160f;
    private const float ContactTideStepMeters = 0.25f;
    private const float MaterialTideStepMeters = 0.025f;
    private readonly List<VoyageObstacleStreaming.StructureVisual> _visibleStructures = [];
    private readonly List<Node3D> _reflectionModels = [];
    private readonly List<VoyageStructureContactPoint> _sectionContacts = [];
    private readonly List<(Vector2 Position, Vector2 Outward)> _impactContacts = [];
    private readonly Dictionary<string, TideBinding> _tideBindings = new(StringComparer.Ordinal);
    private VoyageStructureImpact _structureImpact;
    private VoyageStructureReflection _structureReflection;
    private VoyageStructureWaterline _impactSection;
    private Func<Vector2, float, float> _sampleSection;
    private float _impactSectionTide = float.NaN;
    private VoyageObstacleStreaming _structureStream;
    private ShaderMaterial _structureWaterMaterial;

    private readonly record struct TideBinding(ulong Model, float Elevation);

    private void ConfigureStructureWater(VoyageObstacleStreaming stream)
    {
        _structureStream = stream ?? throw new ArgumentNullException(nameof(stream));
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
        _sea.SetVoyageStructureContact(contact?.Obstacle);
        if (_reflectionModels.Count != 0)
        {
            _structureReflection ??= new VoyageStructureReflection { Name = "StructureReflection" };
            if (!_structureReflection.IsInsideTree()) AddChild(_structureReflection);
            _structureReflection.Present(camera, _structureWaterMaterial, mean, _reflectionModels, delta);
        }
        else _structureReflection?.Clear(_structureWaterMaterial);
        if (contact is { Near: true } nearby) PresentStructureImpact(nearby, camera, mean, air, waveStep);
        else ClearStructureImpact();
    }

    private VoyageObstacleStreaming.StructureVisual? FindContactStructure(Vector2 chart, float mean)
    {
        VoyageObstacleStreaming.StructureVisual? closest = null;
        float contactRange = ImpactRangeMeters;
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
        var section = _sea.VoyageStructureSection(visual.Obstacle);
        float level = Mathf.Snapped(mean - visual.Model.GlobalPosition.Y, ContactTideStepMeters);
        if (_impactSection != section || _impactSectionTide != level) UseImpactSection(section, level);
        _structureImpact ??= new VoyageStructureImpact { Name = "StructureImpact" };
        if (!_structureImpact.IsInsideTree()) AddChild(_structureImpact);
        _structureImpact.Present(_sea, camera, visual.Model, section.Bounds, CollectionsMarshal.AsSpan(_impactContacts), _sampleSection, air, waveStep);
    }

    private void UseImpactSection(VoyageStructureWaterline section, float level)
    {
        if (_impactSection != section) _sampleSection = section.DistanceAt;
        _impactSection = section;
        _impactSectionTide = level;
        section.CollectContacts(level, _sectionContacts);
        _impactContacts.Clear();
        foreach (var point in _sectionContacts) _impactContacts.Add((point.Position, point.Outward));
    }

    private void ClearStructureImpact()
    {
        if (_impactSection == null) return;
        _structureImpact?.Clear();
        _impactSection = null;
        _sampleSection = null;
        _impactSectionTide = float.NaN;
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_sea) && _sea.IsInsideTree()) _sea.SetVoyageStructureContact(null);
        if (IsInstanceValid(_structureReflection) && IsInstanceValid(_structureWaterMaterial))
            _structureReflection.Clear(_structureWaterMaterial);
    }
}
