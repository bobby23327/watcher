using Godot;
using System;

internal sealed partial class VoyageObstacleEffects : Node3D
{
    private const string WaterShaderPath = "res://world/voyage/obstacles/offshore_water_jet.gdshader";
    private const float VisualRange = 240f;
    private const float BellRange = 115f;
    private const float BellInterval = 7f;
    private const float ImpactRearmSeconds = 3.8f;
    private const float MaximumVentLift = 7f;
    private const float ExtremeVentPressure = 0.81f;
    private VoyageObstacleIndex _index;
    private VoyageFrame _frame;
    private Ocean _sea;
    private WatchStation _station;
    private VoyageObstacleAudio _audio;
    private VoyageBlowhole[] _vents;
    private float _lastWaveSeconds = float.NaN;
    private float _presentedWaveSeconds = float.NaN;
    private float _untilBell;
    private float _impactAge = ImpactRearmSeconds;
    private float _impactSize;
    private Vector2 _impactChart;
    private MeshInstance3D _impact;
    private MeshInstance3D _drip;
    private Shader _waterShader;

    internal void Configure(VoyageChart chart, VoyageFrame frame, WatchStation station)
    {
        _index = chart.ObstacleIndex;
        _frame = frame;
        _sea = station.Ocean.Sea;
        _station = station;
        _audio = new(this, station.Audio);
        _vents = Array.ConvertAll(Array.FindAll(chart.Obstacles, static o => o.Kind == VoyageObstacleKind.Blowhole),
            static o => new VoyageBlowhole(o));
    }

    internal void SeekWaveTime()
    {
        float seconds = _sea.VoyageWaveSeconds;
        _lastWaveSeconds = seconds;
        _presentedWaveSeconds = seconds;
        _impactAge = ImpactRearmSeconds;
        foreach (var vent in _vents) vent.Seek(seconds);
    }

    internal void Step(SurveyBoat boat, Vector2 chartPoint, bool canHit)
    {
        float seconds = _sea.VoyageWaveSeconds;
        if (seconds < _lastWaveSeconds) SeekWaveTime();
        if (_lastWaveSeconds == seconds) return;
        _lastWaveSeconds = seconds;
        foreach (var vent in _vents)
        {
            if (vent.Obstacle.DistanceTo(chartPoint) > VisualRange) continue;
            Vector3 position = VentPosition(vent);
            Vector2 mouth = vent.Obstacle.DirectionToChart(new Vector2(0f, -12f));
            float head = _sea.SampleVoyageHeight(new Vector2(position.X, position.Z) + mouth) - _sea.TideLevel;
            vent.Observe(seconds, head);
            if (canHit && vent.Erupting) HitBoat(boat, vent, SurgePosition(vent));
        }
    }

    private static void HitBoat(SurveyBoat boat, VoyageBlowhole vent, Vector3 position)
    {
        Vector3 center = boat.GlobalPosition;
        var away = new Vector2(center.X - position.X, center.Z - position.Z);
        float distance = away.Length();
        if (distance >= VoyageBlowhole.ImpactRadius || Mathf.Abs(center.Y - position.Y) > 6f) return;
        float falloff = 1f - Mathf.SmoothStep(1.2f, VoyageBlowhole.ImpactRadius, distance);
        bool extreme = vent.Pressure >= ExtremeVentPressure && falloff >= 0.7f;
        float lift = extreme ? MaximumVentLift : (1.2f + 2.8f * vent.Pressure) * falloff;
        Vector2 shove = away.Normalized() * (1.8f * vent.Pressure * falloff);
        Vector3 lever = boat.GlobalBasis * new Vector3(0.20f * Mathf.Sign(away.X), -0.20f, 0.35f);
        boat.ApplyHazardImpulse(vent.EventId, new(shove.X, lift, shove.Y), center + lever, extreme);
    }

    internal float RainAccess(Vector3 position, AirConditions air)
    {
        Vector2 chart = ChartPoint(position);
        foreach (var obstacle in _index.CellAt(chart))
        {
            if (obstacle.Kind != VoyageObstacleKind.Platform || obstacle.DistanceTo(chart) > 90f)
                continue;
            float access = PlatformRain(obstacle, chart, position.Y, air);
            if (access < 1f) return access;
        }
        return 1f;
    }

    private static float PlatformRain(VoyageObstacle obstacle, Vector2 point, float height, AirConditions air)
    {
        if (!VoyageStructureKit.TryGetRoofHeight(obstacle, obstacle.ToLocal(point), out float roof)
            && !VoyageStructureKit.TryGetRoofHeight(obstacle, Vector2.Zero, out roof))
            return 1f;
        float distanceUp = roof - height;
        if (distanceUp <= 0.1f) return 1f;
        Vector2 reach = air.Velocity * (distanceUp / Weather.RainFallSpeed);
        Vector2 source = obstacle.ToLocal(point - reach);
        const float EdgeSample = 3.5f;
        int covered = IsCovered(obstacle, source, height) ? 1 : 0;
        if (IsCovered(obstacle, source + Vector2.Right * EdgeSample, height)) ++covered;
        if (IsCovered(obstacle, source + Vector2.Left * EdgeSample, height)) ++covered;
        if (IsCovered(obstacle, source + Vector2.Up * EdgeSample, height)) ++covered;
        if (IsCovered(obstacle, source + Vector2.Down * EdgeSample, height)) ++covered;
        return 1f - covered / 5f;
    }

    private static bool IsCovered(VoyageObstacle obstacle, Vector2 local, float eyeHeight) =>
        VoyageStructureKit.TryGetRoofHeight(obstacle, local, out float roof) && roof >= eyeHeight + 0.1f;

    internal void Present(Vector3 eye, float delta)
    {
        Vector2 chart = ChartPoint(eye);
        var air = _station.Ocean.SampleAt(eye);
        float seconds = _sea.VoyageWaveSeconds;
        float waveStep = float.IsFinite(_presentedWaveSeconds) ? Mathf.Max(0f, seconds - _presentedWaveSeconds) : 0f;
        _presentedWaveSeconds = seconds;
        PresentVents(eye);
        if (waveStep > 0f) PresentBell(chart, delta);
        PresentStructure(chart, air, delta, waveStep);
    }

    private void PresentVents(Vector3 eye)
    {
        foreach (var vent in _vents)
        {
            Vector3 point = VentPosition(vent);
            float distance = new Vector2(point.X - eye.X, point.Z - eye.Z).Length();
            bool near = distance <= VisualRange;
            if (near && distance <= VoyageBlowhole.WarningRange && vent.TakeWarning()) _audio.VentWarning(point);
            if (near && (vent.Warning || vent.Erupting))
            {
                vent.WaterColumn ??= CreateWaterColumn("Blowhole", 0.68f, 1.6f);
                PresentVentColumn(vent, point);
            }
            else
            {
                vent.WaterColumn?.Hide();
                vent.SurgeColumn?.Hide();
            }
        }
    }

    private void PresentVentColumn(VoyageBlowhole vent, Vector3 point)
    {
        float age = vent.Age - VoyageBlowhole.WarningSeconds;
        float shape = vent.Warning ? 0f : ArcEnvelope(age / VoyageBlowhole.EruptionSeconds);
        float lift = Mathf.Lerp(0.55f, 3f + 19f * vent.Pressure, shape);
        float strength = vent.Warning ? 0.42f : Mathf.Lerp(0.25f, 1f, shape);
        SetColumn(vent.WaterColumn, point, lift, 1f + 2.1f * shape, strength, vent.Age);
        vent.SurgeColumn ??= CreateWaterColumn("VentSurge", 0.28f, 1.2f);
        Vector3 surge = SurgePosition(vent);
        surge.Y = _sea.SampleVoyageHeight(new Vector2(surge.X, surge.Z));
        float rise = 0.3f + 14f * vent.Pressure * shape;
        SetColumn(vent.SurgeColumn, surge, rise, 1.5f + 3f * shape, strength, vent.Age);
    }

    private void PresentBell(Vector2 chart, float delta)
    {
        _untilBell -= delta;
        if (_untilBell > 0f) return;
        foreach (var obstacle in _index.CellAt(chart))
        {
            if (obstacle.Kind is not (VoyageObstacleKind.Magnetite or VoyageObstacleKind.BreathingReef)) continue;
            foreach (Vector2 local in VoyageReefKit.WarningAnchors(obstacle))
            {
                Vector2 position = obstacle.ToChart(local);
                if (position.DistanceSquaredTo(chart) > BellRange * BellRange) continue;
                _audio.ShoalBell(WorldPosition(position, 4f));
                _untilBell = BellInterval;
                return;
            }
        }
    }

    private void PresentStructure(Vector2 chart, AirConditions air, float delta, float waveStep)
    {
        VoyageObstacle? nearest = null;
        float distance = VisualRange;
        foreach (var obstacle in _index.CellAt(chart))
        {
            if (!obstacle.IsMegastructure) continue;
            float next = obstacle.DistanceTo(chart);
            if (next >= distance) continue;
            nearest = obstacle;
            distance = next;
        }
        Vector2 source = nearest is { } structure ? NearestOnStructure(structure, chart) : chart;
        var world = WorldPosition(source, 8f);
        float energy = nearest.HasValue ? ResonanceEnergy(world, air) : 0f;
        _audio.PresentResonance(nearest, world, distance, energy, delta);
        PresentImpact(nearest, air, waveStep);
        PresentDrip(nearest, chart, air);
    }

    private float ResonanceEnergy(Vector3 world, AirConditions air)
    {
        float wind = Mathf.SmoothStep(3f, 24f, air.WindSpeed);
        float wave = Mathf.Abs(_sea.SampleVoyageHeight(new Vector2(world.X, world.Z)) - _sea.TideLevel);
        return Mathf.Max(wind, 0.68f * Mathf.SmoothStep(0.12f, 1.6f, wave));
    }

    private static Vector2 NearestOnStructure(VoyageObstacle obstacle, Vector2 chart)
    {
        Vector2 half = obstacle.HalfSize;
        return obstacle.ToChart(obstacle.ToLocal(chart).Clamp(-half, half));
    }

    private void PresentImpact(VoyageObstacle? obstacle, AirConditions air, float delta)
    {
        _impactAge += delta;
        if (delta > 0f && _impactAge >= ImpactRearmSeconds && obstacle is { Kind: VoyageObstacleKind.Fortress } fortress)
            ObserveFortressImpact(fortress, air);
        if (_impactAge >= ImpactRearmSeconds)
        {
            if (IsInstanceValid(_impact)) _impact.Hide();
            return;
        }
        Vector3 source = WorldPosition(_impactChart, _sea.TideLevel);
        float age = _impactAge / ImpactRearmSeconds;
        float envelope = ArcEnvelope(age);
        SetColumn(_impact, source, 0.15f + _impactSize * envelope, 2f + 3.8f * envelope, 0.66f * envelope, _impactAge);
    }

    private void ObserveFortressImpact(VoyageObstacle fortress, AirConditions air)
    {
        Vector2 incoming = air.Heading;
        Vector2 probe = fortress.Center - incoming * 25f;
        var world = WorldPosition(probe, _sea.TideLevel);
        float wave = _sea.SampleVoyageHeight(new Vector2(world.X, world.Z)) - _sea.TideLevel;
        if (wave < 0.78f) return;
        _impact ??= CreateWaterColumn("CaissonWash", 0.86f, 2.3f);
        _impactChart = probe;
        _impactAge = 0f;
        _impactSize = Mathf.Lerp(9.5f, 19f, Mathf.SmoothStep(0.78f, 2.4f, wave));
    }

    private void PresentDrip(VoyageObstacle? obstacle, Vector2 chart, AirConditions air)
    {
        if (obstacle is not { Kind: VoyageObstacleKind.Platform } platform || platform.DistanceTo(chart) > 38f ||
            air.RainRate <= 1f || !VoyageStructureKit.TryGetRoofHeight(platform, new Vector2(12f, -6f), out float roof))
        {
            if (IsInstanceValid(_drip)) _drip.Hide();
            return;
        }
        _drip ??= CreateWaterColumn("PlatformRunoff", 0.22f, 0.42f);
        Vector3 source = WorldPosition(platform.ToChart(new Vector2(12f, -6f)), _sea.TideLevel);
        float strength = Mathf.SmoothStep(1f, 40f, air.RainRate) * 0.62f;
        SetColumn(_drip, source, roof - source.Y, 0.6f, strength, -_sea.VoyageWaveSeconds * 0.63f);
    }

    private MeshInstance3D CreateWaterColumn(string name, float top, float bottom)
    {
        var mesh = new CylinderMesh { Height = 1f, TopRadius = top, BottomRadius = bottom, RadialSegments = 12 };
        _waterShader ??= GD.Load<Shader>(WaterShaderPath) ?? throw new InvalidOperationException($"Missing {WaterShaderPath}.");
        var column = new MeshInstance3D { Name = name, Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new ShaderMaterial { Shader = _waterShader }, Visible = false };
        AddChild(column);
        return column;
    }

    private static void SetColumn(MeshInstance3D mesh, Vector3 bottom, float height, float width, float strength, float age)
    {
        mesh.Position = bottom + Vector3.Up * (height * 0.5f);
        mesh.Scale = new Vector3(width, height, width);
        var material = (ShaderMaterial)mesh.MaterialOverride;
        material.SetShaderParameter("jet_age", age);
        material.SetShaderParameter("strength", strength);
        mesh.Show();
    }

    private static float ArcEnvelope(float time) =>
        Mathf.SmoothStep(0f, 0.26f, time) * (1f - Mathf.SmoothStep(0.4f, 1f, time));

    private Vector2 ChartPoint(Vector3 point) => _frame.ChartPoint(new Vector2(point.X, point.Z));

    private Vector3 WorldPosition(Vector2 chart, float height) =>
        _frame.LocalPosition(new Vector3(chart.X, height, chart.Y));

    private Vector3 VentPosition(VoyageBlowhole vent)
    {
        Vector3 local = VoyageReefKit.EffectAnchor(vent.Obstacle);
        return WorldPosition(vent.Obstacle.ToChart(new Vector2(local.X, local.Z)), local.Y);
    }

    private Vector3 SurgePosition(VoyageBlowhole vent) =>
        WorldPosition(vent.Obstacle.ToChart(VoyageReefKit.SurgeCenter(vent.Obstacle)), _sea.TideLevel);
}
