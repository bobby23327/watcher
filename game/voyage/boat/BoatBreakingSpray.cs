using Godot;
using System;

public partial class BoatBreakingSpray : Node3D
{
    private const float EmissionInterval = 0.05f;
    private const float MinimumSpeed = 0.70f;
    private const float FullSpeed = 4.8f;
    private const float WaveProbeReach = 0.68f;
    private const float WaterClearance = 0.06f;
    private const float WindCarry = 0.065f;
    private const float MaximumWindCarry = 1.25f;
    private const float CulledDistance = 70f;
    private const float OverwashDuration = 0.56f;
    private const float OverwashEmissionInterval = 0.08f;
    private const float OverwashFadeStart = 0.17f;
    private const float MinimumVisibleStrength = 0.015f;
    private const int FoamCapacity = 96;
    private const int AirCapacity = 192;
    private const int FoamPriority = 2;
    private const int SprayPriority = 3;

    // X is half-beam at the design waterline, Y is the lowest wet plating, Z is the station.
    private static readonly Vector3 BowShoulder = new(0.72f, -0.31f, -2.82f);
    private static readonly Vector3 ForwardChine = new(1.08f, -0.46f, -1.35f);
    private static readonly Vector3 SternQuarter = new(1.04f, -0.33f, 2.86f);
    private static readonly Vector3 AftChine = new(1.12f, -0.47f, 1.46f);

    private static readonly OverwashStation[] OverwashStations =
    {
        new(new(0f, 0f, -3.86f), Vector3.Forward, Tile.OverwashCurl),
        new(new(0.53f, 0f, -3.30f), new(0.77f, 0f, -0.64f), Tile.OverwashPlume),
        new(new(1.14f, 0f, -0.32f), Vector3.Right, Tile.OverwashPlume),
        new(new(1.08f, 0f, 2.62f), new(0.88f, 0f, 0.47f), Tile.OverwashPlume),
        new(new(0f, 0f, 3.50f), Vector3.Back, Tile.OverwashCurl),
        new(new(-1.08f, 0f, 2.62f), new(-0.88f, 0f, 0.47f), Tile.OverwashPlume),
        new(new(-1.14f, 0f, -0.32f), Vector3.Left, Tile.OverwashPlume),
        new(new(-0.53f, 0f, -3.30f), new(-0.77f, 0f, -0.64f), Tile.OverwashPlume),
    };

    [Export] public Texture2D Atlas { get; set; }

    private enum Tile { Fan, Streak, Foam, Beads, OverwashCurl, OverwashPlume, OverwashFoam, OverwashMist }
    private readonly record struct Contact(Vector3 Point, Vector3 Outward, float Slope, float Strength, bool Port);
    private readonly record struct OverwashStation(Vector3 Position, Vector3 Normal, Tile AirTile);

    private readonly Random _random = new(56291);
    private SurveyBoat _hull;
    private BoatBreakingSprayBatch _foam;
    private BoatBreakingSprayBatch _air;
    private double _clock;
    private float _step;
    private float _untilEmission;
    private double _nextOverwashEmission;
    private float _overwashAge = OverwashDuration;
    private float _overwashStrength;

    public override void _Ready()
    {
        _hull = GetParent<SurveyBoat>();
        const string OverwashAtlasPath = "res://game/voyage/boat/spray/boat_bow_volume.png";
        var overwashAtlas = GD.Load<Texture2D>(OverwashAtlasPath);
        ValidateAtlas(Atlas, "launch spray");
        ValidateAtlas(overwashAtlas, "launch overwash");
        var shader = GD.Load<Shader>("res://game/voyage/boat/BoatBreakingSpray.gdshader")
            ?? throw new InvalidOperationException("The launch spray shader must be imported.");
        var mesh = new QuadMesh { Size = Vector2.One };
        _foam = new(this, "Foam", mesh, Material(shader, overwashAtlas, true, FoamPriority), FoamCapacity, 1, CulledDistance);
        _air = new(this, "Air", mesh, Material(shader, overwashAtlas, false, SprayPriority), AirCapacity,
            CoastalSubmersion.AirborneMask, CulledDistance);
        SetProcess(false);
    }

    private static void ValidateAtlas(Texture2D atlas, string use)
    {
        if (atlas == null || atlas.GetWidth() < 2 || atlas.GetWidth() != atlas.GetHeight() || atlas.GetWidth() % 2 != 0)
            throw new InvalidOperationException($"The {use} requires an even square 2×2 atlas.");
    }

    private ShaderMaterial Material(Shader shader, Texture2D overwashAtlas, bool surface, int priority)
    {
        var material = new ShaderMaterial { Shader = shader, RenderPriority = priority };
        material.SetShaderParameter("spray_atlas", Atlas);
        material.SetShaderParameter("overwash_atlas", overwashAtlas);
        material.SetShaderParameter("surface_foam", surface);
        return material;
    }

    internal void Present(Transform3D pose, Vector3 velocity, Vector2 flow, Vector2 wind,
        Func<Vector2, float> surfaceHeight, float delta, bool nearby)
    {
        _clock += delta;
        _step = delta;
        float time = (float)_clock;
        _foam.Expire(time);
        _air.Expire(time);
        if (nearby)
        {
            EmitFromMotion(pose, velocity, flow, wind, surfaceHeight, delta, time);
            EmitOverwash(pose, flow, wind, surfaceHeight, delta, time);
            _foam.Upload();
            _air.Upload();
        }
        else
        {
            _untilEmission = 0f;
            _overwashAge = OverwashDuration;
        }
        bool visible = _foam.Active || _air.Active;
        if (IsProcessing() != visible) SetProcess(visible);
    }

    public override void _Process(double delta)
    {
        float time = (float)(_clock + _step * Engine.GetPhysicsInterpolationFraction());
        var hullFromWorld = new Projection(_hull.GetGlobalTransformInterpolated().AffineInverse());
        _foam.Advance(time, hullFromWorld);
        _air.Advance(time, hullFromWorld);
    }

    private void EmitFromMotion(Transform3D pose, Vector3 velocity, Vector2 flow, Vector2 wind,
        Func<Vector2, float> surfaceHeight, float delta, float time)
    {
        var starboard = new Vector3(pose.Basis.X.X, 0f, pose.Basis.X.Z).Normalized();
        var ahead = Vector3.Up.Cross(starboard);
        var current = Horizontal(flow);
        float speed = (velocity - current).Dot(ahead);
        float motion = Mathf.SmoothStep(MinimumSpeed, FullSpeed, Mathf.Abs(speed));
        if (motion <= 0f)
        {
            _untilEmission = 0f;
            return;
        }
        if (!TakeEmissionStep(delta)) return;
        bool reverse = speed < 0f;
        var aft = reverse ? ahead : -ahead;
        var breeze = WindDrift(wind);
        EmitSide(pose, starboard, aft, current, breeze, surfaceHeight, motion, reverse, false, time);
        EmitSide(pose, -starboard, aft, current, breeze, surfaceHeight, motion, reverse, true, time);
    }

    internal void Overtop(float strength)
    {
        if (!(strength >= 0f && strength <= 1f)) throw new ArgumentOutOfRangeException(nameof(strength));
        _overwashStrength = strength;
        _overwashAge = 0f;
        _nextOverwashEmission = _clock;
    }

    private void EmitOverwash(Transform3D pose, Vector2 flow, Vector2 wind, Func<Vector2, float> surfaceHeight,
        float delta, float time)
    {
        if (_overwashAge >= OverwashDuration) return;
        float age = _overwashAge;
        _overwashAge += delta;
        if (_clock < _nextOverwashEmission) return;
        _nextOverwashEmission = _clock + OverwashEmissionInterval;
        float force = _overwashStrength * (1f - Mathf.SmoothStep(OverwashFadeStart, OverwashDuration, age));
        var current = Horizontal(flow);
        var breeze = WindDrift(wind);
        foreach (var station in OverwashStations)
        {
            Contact contact = SampleOverwash(pose, station, surfaceHeight, force);
            if (contact.Strength >= MinimumVisibleStrength)
                EmitOverwashLayers(pose.Origin, station.AirTile, contact, current, breeze, time);
        }
    }

    private static Contact SampleOverwash(Transform3D pose, OverwashStation station, Func<Vector2, float> surfaceHeight, float force)
    {
        const float SplashThreshold = 0.03f;
        const float FullSplashLoad = 0.64f;
        var worldPoint = pose * station.Position;
        var outward = ((pose.Basis * station.Normal) with { Y = 0f }).Normalized();
        float height = surfaceHeight(new(worldPoint.X, worldPoint.Z));
        if (!float.IsFinite(height)) throw new InvalidOperationException("Launch overwash requires a finite rendered water height.");
        float inundation = height - worldPoint.Y;
        float load = Mathf.SmoothStep(SplashThreshold, FullSplashLoad, inundation);
        // The stem rakes forward and the shoulders flare as the wave rises up the hull.
        float sweep = WaterClearance + Mathf.Clamp(inundation, 0f, 0.8f) * 0.28f;
        var point = (worldPoint + outward * sweep) with { Y = height + WaterClearance };
        return new(point, outward, 0f, force * load, station.Position.X < 0f);
    }

    private void EmitOverwashLayers(Vector3 anchor, Tile airTile, Contact hit, Vector3 current, Vector3 breeze, float time)
    {
        float energy = hit.Strength;
        var lateral = Vector3.Up.Cross(hit.Outward);
        var waterDrift = hit.Outward * (0.7f + energy * 1.1f) + current;
        var strip = hit with { Point = hit.Point + hit.Outward * 0.18f };
        EmitSurfacePatch(anchor, strip, waterDrift, hit.Outward, new(1.2f + energy, 0.92f + 0.7f * energy),
            time, 0.44f + energy * 0.14f, 0.92f * Mathf.Sqrt(energy), Tile.OverwashFoam);

        var jet = waterDrift + breeze * 0.7f + lateral * Range(-0.48f, 0.48f);
        EmitAir(anchor, hit.Point + hit.Outward * 0.12f, jet, new(0.82f + energy, 0.72f + 1.48f * energy),
            time, Range(0.49f, 0.64f) + energy * 0.14f, airTile, hit.Port, 0.95f * Mathf.Sqrt(energy));

        float billow = Mathf.SmoothStep(0.32f, 0.78f, energy);
        if (billow < MinimumVisibleStrength) return;
        var mist = waterDrift * 1.5f + breeze + lateral * Range(-0.8f, 0.8f);
        var mistOrigin = hit.Point + hit.Outward * 0.38f + Vector3.Up * (0.16f + billow * 0.24f);
        EmitAir(anchor, mistOrigin, mist, new(1.38f + 0.9f * billow, 0.94f + 0.73f * billow),
            time, 0.57f + billow * 0.26f, Tile.OverwashMist, !hit.Port, 0.62f * billow);
    }

    private bool TakeEmissionStep(float delta)
    {
        _untilEmission -= delta;
        if (_untilEmission > 0f) return false;
        _untilEmission = Mathf.PosMod(_untilEmission, EmissionInterval);
        if (_untilEmission < 0.0001f) _untilEmission = EmissionInterval;
        return true;
    }

    private void EmitSide(Transform3D pose, Vector3 outward, Vector3 aft, Vector3 current, Vector3 breeze,
        Func<Vector2, float> surfaceHeight, float motion, bool reverse, bool port, float time)
    {
        var station = reverse ? SternQuarter.Lerp(AftChine, Next()) : BowShoulder.Lerp(ForwardChine, Next());
        var contact = SampleContact(pose, station, outward, surfaceHeight, motion, port);
        if (contact.Strength < MinimumVisibleStrength) return;
        EmitFoam(pose.Origin, contact, aft, current, time);
        var drift = current + breeze;
        EmitFan(pose.Origin, contact, aft, drift, time);
        EmitStreak(pose.Origin, contact, aft, drift, time);
        EmitBeads(pose.Origin, contact, aft, drift, time);
    }

    private static Contact SampleContact(Transform3D pose, Vector3 station, Vector3 outward,
        Func<Vector2, float> surfaceHeight, float motion, bool port)
    {
        var foot = pose * new Vector3(port ? -station.X : station.X, 0f, station.Z);
        float height = surfaceHeight(new(foot.X, foot.Z));
        var outside = foot + outward * WaveProbeReach;
        float fartherHeight = surfaceHeight(new(outside.X, outside.Z));
        if (!float.IsFinite(height) || !float.IsFinite(fartherHeight))
            throw new InvalidOperationException("Launch spray requires finite wave heights.");
        float waterline = height - foot.Y;
        float slope = Mathf.Clamp((fartherHeight - height) / WaveProbeReach, -0.85f, 0.85f);
        float wetHull = Mathf.SmoothStep(station.Y, -0.06f, waterline);
        float load = Mathf.SmoothStep(-0.09f, 0.48f, waterline + Mathf.Max(0f, slope) * 0.22f);
        // The plating flares above the design line, so carry the emitter out as the side gets wet.
        foot += outward * (WaterClearance + Mathf.Clamp(waterline, -0.25f, 0.7f) * 0.16f);
        return new(foot with { Y = height + WaterClearance }, outward, slope, motion * wetHull * (0.44f + 0.56f * load), port);
    }

    private void EmitFoam(Vector3 anchor, Contact hit, Vector3 aft, Vector3 current, float time)
    {
        float energy = hit.Strength;
        var transport = aft * 0.85f + hit.Outward * (0.55f + 0.95f * energy) + current;
        var length = (aft + hit.Outward * 0.5f).Normalized();
        float lifetime = Range(0.40f, 0.57f) + 0.08f * energy;
        var longStreak = hit with { Point = hit.Point + hit.Outward * 0.18f };
        EmitSurfacePatch(anchor, longStreak, transport, length, new(0.42f + 0.65f * energy, 0.64f + 1.35f * energy),
            time, lifetime, 0.86f * Mathf.Sqrt(energy));
        float takeoff = Mathf.SmoothStep(0.51f, 0.84f, energy);
        if (takeoff > 0.015f)
            EmitSurfacePatch(anchor, hit, transport * 0.45f, length, new(0.58f, 1.04f),
                time, 0.28f + 0.14f * takeoff, 0.82f * takeoff);
    }

    private void EmitSurfacePatch(Vector3 anchor, Contact hit, Vector3 transport, Vector3 lengthAxis, Vector2 size,
        float time, float lifetime, float opacity, Tile tile = Tile.Foam)
    {
        var sideways = lengthAxis.Cross(Vector3.Up) * size.X;
        var length = lengthAxis * size.Y;
        var slopedAcross = sideways with { Y = hit.Slope * sideways.Dot(hit.Outward) };
        var slopedLength = length with { Y = hit.Slope * length.Dot(hit.Outward) };
        var slopedTravel = transport with { Y = hit.Slope * transport.Dot(hit.Outward) + 0.04f };
        // Store the short surface advection in the third basis column.
        var basis = new Basis(slopedAcross, slopedLength, slopedTravel);
        _foam.Emit(anchor, hit.Point, basis, time, lifetime, Seed(tile, hit.Port), opacity);
    }

    private void EmitFan(Vector3 anchor, Contact hit, Vector3 aft, Vector3 drift, float time)
    {
        float energy = hit.Strength;
        var flight = Flight(hit, aft, drift, Range(0.60f, 1.05f) + 1.5f * energy, Range(0.48f, 0.95f));
        EmitAir(anchor, hit.Point, flight, new(0.68f + 1.0f * energy, 0.63f + 1.18f * energy),
            time, Range(0.50f, 0.70f) + 0.19f * energy, Tile.Fan, hit.Port, 0.81f * energy);
    }

    private void EmitStreak(Vector3 anchor, Contact hit, Vector3 aft, Vector3 drift, float time)
    {
        float energy = hit.Strength;
        var flight = Flight(hit, aft, drift, Range(1.0f, 1.9f) + 1.9f * energy, Range(1.6f, 2.2f));
        EmitAir(anchor, hit.Point + hit.Outward * 0.15f, flight,
            new(0.37f + 0.62f * energy, 1.02f + 0.96f * energy),
            time, Range(0.42f, 0.62f), Tile.Streak, hit.Port, 0.75f * energy);
    }

    private void EmitBeads(Vector3 anchor, Contact hit, Vector3 aft, Vector3 drift, float time)
    {
        float energy = hit.Strength;
        var flight = Flight(hit, aft, drift, Range(1.0f, 2.15f) + 1.3f * energy, Range(1.0f, 2.5f));
        EmitAir(anchor, hit.Point + Vector3.Up * 0.12f, flight,
            new(1.1f + 1.03f * energy, 0.90f + 0.94f * energy),
            time, Range(0.67f, 0.94f) + 0.12f * energy, Tile.Beads, hit.Port, 0.72f * energy);
    }

    private static Vector3 Flight(Contact hit, Vector3 aft, Vector3 drift, float outward, float rearward)
    {
        var flight = hit.Outward * outward + aft * rearward + drift;
        return flight + hit.Outward * Mathf.Max(0f, 0.2f - flight.Dot(hit.Outward));
    }

    private void EmitAir(Vector3 anchor, Vector3 point, Vector3 flight, Vector2 size, float time, float duration,
        Tile tile, bool port, float opacity)
    {
        var width = flight.Cross(Vector3.Up).Normalized() * size.X;
        var basis = new Basis(width, Vector3.Up * size.Y, flight);
        _air.Emit(anchor, point, basis, time, duration, Seed(tile, port), opacity);
    }

    internal void Reset()
    {
        _foam.Clear();
        _air.Clear();
        _untilEmission = 0f;
        _overwashAge = OverwashDuration;
        SetProcess(false);
    }

    internal void Rebase(Vector3 shift)
    {
        _foam.Rebase(shift);
        _air.Rebase(shift);
    }

    private float Seed(Tile tile, bool port) => (float)tile + (port ? 0.50f : 0f) + Range(0.025f, 0.475f);
    private float Range(float minimum, float maximum) => Mathf.Lerp(minimum, maximum, Next());
    private float Next() => _random.NextSingle();
    private static Vector3 WindDrift(Vector2 wind) => (Horizontal(wind) * WindCarry).LimitLength(MaximumWindCarry);
    private static Vector3 Horizontal(Vector2 point) => new(point.X, 0f, point.Y);
}
