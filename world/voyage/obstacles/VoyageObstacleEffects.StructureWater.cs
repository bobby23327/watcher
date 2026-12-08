using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageObstacleEffects
{
    private const float StructureContactRangeMeters = 160f;
    private const float ContactTideStepMeters = 0.25f;
    private const float MaterialTideStepMeters = 0.025f;
    private const int MaxConcurrentImpacts = 2;

    private readonly List<VoyageObstacleStreaming.StructureVisual> _visibleObstacles = [];
    private readonly List<Node3D> _reflectionModels = [];
    private readonly List<ImpactTarget> _impactTargets = [];
    private readonly List<WaterlineContact> _contactScratch = [];
    private readonly Dictionary<string, TideBinding> _tideBindings = new(StringComparer.Ordinal);
    private readonly ImpactSlot[] _impactSlots = [new(0), new(1)];
    private VoyageStructureReflection _structureReflection;
    private VoyageObstacleStreaming _structureStream;
    private VoyageIslandContacts _islandContacts;
    private ShaderMaterial _structureWaterMaterial;

    private readonly record struct TideBinding(ulong Model, float Elevation);

    private readonly record struct ImpactTarget(string Key, IWaterlineSection Section, Transform3D Pose,
        WaterlineContact[] Contacts, float DistanceMeters, Node3D WetnessReceiver, float MeanSeaLevelY);

    private sealed class ImpactSlot(int index)
    {
        internal int Index { get; } = index;
        internal string Key;
        internal VoyageStructureImpact Presenter;
        internal IWaterlineSection CachedSection;
        internal float CachedTide = float.NaN;
        internal WaterlineContact[] CachedContacts;

        internal WaterlineContact[] ResolveContacts(IWaterlineSection section, float level, List<WaterlineContact> scratch)
        {
            if (CachedSection == section && CachedTide == level && CachedContacts != null) return CachedContacts;
            section.CollectContacts(level, scratch);
            CachedSection = section;
            CachedTide = level;
            CachedContacts = scratch.ToArray();
            return CachedContacts;
        }

        internal void Clear()
        {
            Key = null;
            CachedSection = null;
            CachedContacts = null;
            CachedTide = float.NaN;
            Presenter?.Clear();
        }
    }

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
        _structureStream.CollectVisibleStructures(_visibleObstacles);
        float mean = _sea.TideLevel + _sea.GlobalPosition.Y;
        VoyageObstacleStreaming.StructureVisual? contact = PrepareStructures(chart, mean);
        bool withinContactRange = contact?.Obstacle.DistanceTo(chart) < StructureContactRangeMeters;
        _sea.SetVoyageStructureContact(withinContactRange ? contact?.Obstacle : null);
        PresentReflections(camera, mean, delta);
        PresentWaterlineImpacts(camera, chart, mean, air, waveStep);
    }

    private void PresentReflections(Camera3D camera, float mean, float delta)
    {
        if (_reflectionModels.Count != 0)
        {
            _structureReflection ??= new VoyageStructureReflection { Name = "StructureReflection" };
            if (!_structureReflection.IsInsideTree()) AddChild(_structureReflection);
        }
        _structureReflection?.Present(camera, _structureWaterMaterial, mean, _reflectionModels, delta);
    }

    private VoyageObstacleStreaming.StructureVisual? PrepareStructures(Vector2 chart, float mean)
    {
        VoyageObstacleStreaming.StructureVisual? closest = null;
        float contactRange = VoyageStructureImpact.SprayRangeMeters;
        _reflectionModels.Clear();
        foreach (var visual in _visibleObstacles)
        {
            if (!visual.Obstacle.IsMegastructure) continue;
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

    private void PresentWaterlineImpacts(Camera3D camera, Vector2 chart, float mean, AirConditions air, float waveStep)
    {
        CollectImpactTargets(chart, mean);
        int activeCount = Math.Min(_impactTargets.Count, MaxConcurrentImpacts);
        Span<int> assignment = stackalloc int[MaxConcurrentImpacts];
        assignment.Fill(-1);
        Span<bool> targetTaken = stackalloc bool[MaxConcurrentImpacts];
        // Preserve existing slot ownership so live spray bursts never pop when another obstacle enters range.
        for (int s = 0; s < _impactSlots.Length; s++)
        for (int t = 0; t < activeCount; t++)
        {
            if (targetTaken[t] || _impactSlots[s].Key != _impactTargets[t].Key) continue;
            assignment[s] = t;
            targetTaken[t] = true;
            break;
        }
        for (int t = 0; t < activeCount; t++)
        {
            if (targetTaken[t]) continue;
            for (int s = 0; s < _impactSlots.Length; s++)
            {
                if (assignment[s] >= 0) continue;
                assignment[s] = t;
                break;
            }
        }
        for (int s = 0; s < _impactSlots.Length; s++)
        {
            int targetIndex = assignment[s];
            if (targetIndex < 0) { _impactSlots[s].Clear(); continue; }
            PresentSlot(_impactSlots[s], _impactTargets[targetIndex], camera, mean, air, waveStep);
        }
    }

    private void CollectImpactTargets(Vector2 chart, float mean)
    {
        _impactTargets.Clear();
        float range = VoyageStructureImpact.SprayRangeMeters;
        var shore = _islandContacts.ForObserver(chart, mean, range);
        if (shore != null)
        {
            var origin = _frame.LocalPosition(new Vector3(shore.Waterline.Center.X, 0f, shore.Waterline.Center.Y));
            var bounds = shore.Waterline.ChartBounds;
            float distance = chart.DistanceTo(chart.Clamp(bounds.Position, bounds.End));
            _impactTargets.Add(new($"island:{shore.Waterline.Center}", shore.Waterline.Section,
                new(Basis.Identity, origin), shore.Contacts, distance, null, mean));
        }
        foreach (var visual in _visibleObstacles)
        {
            float distance = visual.Obstacle.DistanceTo(chart);
            if (distance >= range) continue;
            IWaterlineSection section = visual.Obstacle.IsMegastructure
                ? _sea.VoyageStructureWaterlineAt(visual.Obstacle).Section
                : VoyageReefKit.Waterline(visual.Obstacle);
            Node3D wetness = visual.Obstacle.IsMegastructure && visual.Near ? visual.Model : null;
            float targetMean = visual.Obstacle.IsMegastructure
                ? mean
                : _sea.MeanVoyageSurfaceLevelAtChart(visual.Obstacle.Center);
            _impactTargets.Add(new($"obstacle:{visual.Obstacle.Id}", section,
                visual.Model.GlobalTransform, null, distance, wetness, targetMean));
        }
        if (_impactTargets.Count > 1)
            _impactTargets.Sort(static (a, b) => a.DistanceMeters.CompareTo(b.DistanceMeters));
    }

    private void PresentSlot(ImpactSlot slot, ImpactTarget target, Camera3D camera, float mean, AirConditions air, float waveStep)
    {
        slot.Key = target.Key;
        WaterlineContact[] contacts = target.Contacts;
        if (contacts == null)
        {
            float level = Mathf.Snapped(target.MeanSeaLevelY - target.Pose.Origin.Y, ContactTideStepMeters);
            contacts = slot.ResolveContacts(target.Section, level, _contactScratch);
        }
        EnsurePresenter(slot).Present(_sea, camera, target.Section, target.Pose, contacts, air, waveStep, target.WetnessReceiver);
    }

    private VoyageStructureImpact EnsurePresenter(ImpactSlot slot)
    {
        slot.Presenter ??= new VoyageStructureImpact { Name = slot.Index == 0 ? "StructureImpact" : $"StructureImpact{slot.Index}" };
        if (!slot.Presenter.IsInsideTree()) AddChild(slot.Presenter);
        return slot.Presenter;
    }

    private void ClearWaterlineImpact()
    {
        foreach (var slot in _impactSlots) slot.Clear();
    }

    public override void _ExitTree()
    {
        _islandContacts?.Release();
        if (IsInstanceValid(_sea) && _sea.IsInsideTree()) _sea.SetVoyageStructureContact(null);
        if (IsInstanceValid(_structureReflection) && IsInstanceValid(_structureWaterMaterial))
            _structureReflection.Clear(_structureWaterMaterial);
    }
}
