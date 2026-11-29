using Godot;
using System;
using System.Collections.Generic;

internal sealed class SeaPhenomenonDirector
{
    internal const string IceSampleId = "offshore-ice-sample";
    private const double CheckInterval = 15d;
    private const double RestSeconds = 120d;
    private const double RestTravel = 400d;
    private const float MinimumDistance = 350f;
    private const float MaximumDistance = 650f;
    private const float HalfFan = 50f * Mathf.Pi / 180f;
    private const int SiteAttempts = 12;
    private static readonly SeaPhenomenonKind[] LargeKinds = [SeaPhenomenonKind.Fog, SeaPhenomenonKind.Ice, SeaPhenomenonKind.Whale];
    private static readonly SeaPhenomenonKind[] EcosystemKinds = [SeaPhenomenonKind.Seal, SeaPhenomenonKind.Bioluminescence];
    private readonly Node3D _parent;
    private readonly Ocean _ocean;
    private readonly Func<SeaPhenomenonKind, Vector2, float> _suitability;
    private readonly Func<Vector2, float?> _sealHeight;
    private readonly IReadOnlyList<Vector2> _sealSites;
    private readonly SeaPhenomenonMeshes _meshes = new();
    private readonly Slot _large;
    private readonly Slot _ecosystem;
    private double _lastTime;
    private double _nextCheck;
    private double _travel;
    private Vector2 _lastBoat;
    private Vector2 _origin;
    private bool _started;

    internal SeaPhenomenonDirector(Node3D parent, Ocean ocean, Func<SeaPhenomenonKind, Vector2, float> suitability,
        Func<Vector2, float?> sealHeight, ulong worldSeed, IReadOnlyList<Vector2> sealSites = null)
    {
        _parent = parent ?? throw new ArgumentNullException(nameof(parent));
        _ocean = ocean ?? throw new ArgumentNullException(nameof(ocean));
        _suitability = suitability ?? throw new ArgumentNullException(nameof(suitability));
        _sealHeight = sealHeight ?? throw new ArgumentNullException(nameof(sealHeight));
        _sealSites = sealSites;
        _large = new(LargeKinds, Seed(worldSeed));
        _ecosystem = new(EcosystemKinds, Seed(worldSeed ^ 0x9e3779b97f4a7c15UL));
    }

    internal SeaPhenomenonKind? LargeKind => _large.Active?.Kind;
    internal SeaPhenomenonKind? EcosystemKind => _ecosystem.Active?.Kind;
    internal WhaleEncounterState? Whale => (_large.Active as WhaleEncounter)?.State(_origin);
    internal SeaPhenomenonPatch? WhaleFootprint => (_large.Active as WhaleEncounter)?.Footprint(_origin);
    internal SeaPhenomenonPatch? IceDamping => (_large.Active as IceEncounter)?.Damping(_origin);
    internal SeaPhenomenonPatch? Bioluminescence => (_ecosystem.Active as BiolumEncounter)?.Patch(_origin);
    internal SealEncounterState? Seals => (_ecosystem.Active as SealEncounter)?.State();
    internal int NearIceCount => (_large.Active as IceEncounter)?.NearCount ?? 0;

    internal float FogAt(Vector3 position) =>
        FogAtChart(position + SeaPhenomenon.Point(_origin, 0f));

    internal float FogAtChart(Vector3 position)
    {
        if (!position.IsFinite()) throw new ArgumentOutOfRangeException(nameof(position));
        return _large.Active is FogBank fog ? fog.DensityAt(position) : 0f;
    }

    internal bool TryGetIceSample(out Vector3 position, out Vector3 velocity, out CollisionObject3D collider)
    {
        if (_large.Active is IceEncounter ice) return ice.TryGetSample(out position, out velocity, out collider);
        position = velocity = default;
        collider = null;
        return false;
    }

    internal bool TakeIceSample() => _large.Active is IceEncounter ice && ice.TakeSample();

    internal bool TryPushIce(Vector3 hookThroat, Vector2 direction, out Vector3 contact)
    {
        if (!hookThroat.IsFinite()) throw new ArgumentOutOfRangeException(nameof(hookThroat));
        if (!direction.IsFinite()) throw new ArgumentOutOfRangeException(nameof(direction));
        contact = default;
        return _large.Active is IceEncounter ice && ice.TryPush(hookThroat, direction, out contact);
    }

    internal void Step(in SeaPhenomenonFrame frame)
    {
        frame.Validate();
        float environmentDelta = RecordFrame(frame);
        AdvanceSlot(_large, frame, environmentDelta);
        AdvanceSlot(_ecosystem, frame, environmentDelta);
        if (frame.EnvironmentSeconds < _nextCheck) return;
        _nextCheck = frame.EnvironmentSeconds + CheckInterval;
        if (!frame.AllowSpawn) return;
        CheckSlot(_large, frame);
        CheckSlot(_ecosystem, frame);
    }

    internal void ForceEncounter(SeaPhenomenonKind kind, Vector2 chartPosition, in SeaPhenomenonFrame frame)
    {
        frame.Validate();
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!chartPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartPosition));
        var slot = kind is SeaPhenomenonKind.Seal or SeaPhenomenonKind.Bioluminescence ? _ecosystem : _large;
        var seed = (uint)BitConverter.SingleToInt32Bits(chartPosition.X) |
            ((ulong)(uint)BitConverter.SingleToInt32Bits(chartPosition.Y) << 32);
        var encounter = Create(kind, chartPosition, new Random(Seed(seed ^ (ulong)kind)), frame);
        slot.Replace(encounter);
        _origin = frame.ChartOrigin;
        encounter.Appear();
        encounter.Step(frame with { Delta = 0f }, 0f);
    }

    internal void Reset()
    {
        _large.Reset();
        _ecosystem.Reset();
        _started = false;
        _travel = 0;
    }

    private float RecordFrame(in SeaPhenomenonFrame frame)
    {
        double time = frame.EnvironmentSeconds;
        Vector2 position = frame.BoatChart;
        float elapsed = 0f;
        if (_started)
        {
            if (time < _lastTime) throw new ArgumentOutOfRangeException(nameof(frame), "Encounter playback clock moved backwards.");
            elapsed = (float)Math.Min(time - _lastTime, CheckInterval);
            _travel += position.DistanceTo(_lastBoat);
        }
        else _nextCheck = time + CheckInterval;
        (_started, _lastTime, _lastBoat, _origin) = (true, time, position, frame.ChartOrigin);
        return elapsed;
    }

    private void AdvanceSlot(Slot slot, in SeaPhenomenonFrame frame, float environmentDelta)
    {
        if (slot.Active == null) return;
        slot.Active.Step(frame, environmentDelta);
        if (!slot.Active.Finished) return;
        slot.Replace(null);
        slot.ReadyTime = frame.EnvironmentSeconds + RestSeconds;
        slot.ReadyTravel = _travel + RestTravel;
    }

    private void CheckSlot(Slot slot, in SeaPhenomenonFrame frame)
    {
        if (slot.Active != null || frame.EnvironmentSeconds < slot.ReadyTime || _travel < slot.ReadyTravel) return;
        int first = slot.Random.Next(slot.Kinds.Length);
        for (int offset = 0; offset < slot.Kinds.Length; offset++)
        {
            SeaPhenomenonKind kind = slot.Kinds[(first + offset) % slot.Kinds.Length];
            if (!SeaPhenomenonConditions.Allows(kind, frame)) continue;
            var site = FindSite(kind, slot.Random, frame);
            if (site is not Vector2 point) continue;
            var encounter = Create(kind, point, new Random(slot.Random.Next()), frame);
            slot.Replace(encounter);
            encounter.Step(frame with { Delta = 0f }, 0f);
            return;
        }
    }

    private Vector2? FindSite(SeaPhenomenonKind kind, Random random, in SeaPhenomenonFrame frame)
    {
        Vector2 heading = frame.Heading.Normalized();
        var selection = new SiteSelection();
        if (kind == SeaPhenomenonKind.Seal && _sealSites != null)
        {
            for (int i = 0; i < _sealSites.Count; i++)
            {
                Vector2 point = _sealSites[i];
                Vector2 offset = point - frame.BoatChart;
                float distance = offset.Length();
                if (distance < MinimumDistance || distance > MaximumDistance || offset.Dot(heading) < distance * Mathf.Cos(HalfFan)) continue;
                ConsiderSite(kind, point, frame.Tide, random, ref selection);
            }
        }
        else
        {
            for (int attempt = 0; attempt < SiteAttempts; attempt++)
            {
                float angle = SeaPhenomenon.Range(random, -HalfFan, HalfFan);
                float distance = SeaPhenomenon.Range(random, MinimumDistance, MaximumDistance);
                Vector2 point = frame.BoatChart + heading.Rotated(angle) * distance;
                ConsiderSite(kind, point, frame.Tide, random, ref selection);
            }
        }
        return selection.Point;
    }

    private void ConsiderSite(SeaPhenomenonKind kind, Vector2 point, float tide, Random random, ref SiteSelection selection)
    {
        float score = _suitability(kind, point);
        if (!float.IsFinite(score) || score < 0f)
            throw new InvalidOperationException($"Invalid {kind} suitability at {point}.");
        if (score == 0f || kind == SeaPhenomenonKind.Seal && !SealEncounter.HasPair(point, _sealHeight, tide)) return;
        selection.Weight += score;
        if (random.NextDouble() * selection.Weight < score) selection.Point = point;
    }

    private SeaPhenomenon Create(SeaPhenomenonKind kind, Vector2 point, Random random, in SeaPhenomenonFrame frame) => kind switch
    {
        SeaPhenomenonKind.Fog => new FogBank(_parent, point, random, frame.Air.Heading),
        SeaPhenomenonKind.Ice => new IceEncounter(_parent, _ocean, _meshes, point, random, frame.Air.Heading),
        SeaPhenomenonKind.Whale => new WhaleEncounter(_parent, _ocean, _meshes, point, random, frame.Heading),
        SeaPhenomenonKind.Seal => new SealEncounter(_parent, _ocean, _meshes, point, random, _sealHeight, frame),
        SeaPhenomenonKind.Bioluminescence => new BiolumEncounter(point, random, frame.Air.Heading),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static int Seed(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
        return unchecked((int)(value ^ (value >> 31)));
    }

    private struct SiteSelection
    {
        internal Vector2? Point;
        internal double Weight;
    }

    private sealed class Slot(SeaPhenomenonKind[] kinds, int seed)
    {
        internal SeaPhenomenonKind[] Kinds { get; } = kinds;
        internal Random Random { get; private set; } = new(seed);
        internal SeaPhenomenon Active { get; private set; }
        internal double ReadyTime { get; set; }
        internal double ReadyTravel { get; set; }

        internal void Replace(SeaPhenomenon encounter)
        {
            Active?.Release();
            Active = encounter;
        }

        internal void Reset()
        {
            Replace(null);
            ReadyTime = ReadyTravel = 0d;
            Random = new(seed);
        }
    }
}

internal static class SeaPhenomenonConditions
{
    internal const float SealWaveLimit = 0.85f;
    private const float FogWindLimit = 11f;
    private const float FogRainLimit = 4f;
    private const float SealWindLimit = 12f;
    private const float WhaleWaveLimit = 1.25f;
    private const float BloomWaveLimit = 1.1f;
    private const float BloomNightThreshold = 0.65f;

    internal static bool Allows(SeaPhenomenonKind kind, in SeaPhenomenonFrame frame)
    {
        if (frame.StormApproaching) return false;
        return kind switch
        {
            SeaPhenomenonKind.Fog => frame.Air.WindSpeed <= FogWindLimit && frame.Air.RainRate < FogRainLimit,
            SeaPhenomenonKind.Ice => true,
            SeaPhenomenonKind.Whale => frame.WaveRms <= WhaleWaveLimit,
            SeaPhenomenonKind.Seal => frame.WaveRms <= SealWaveLimit && frame.Air.WindSpeed < SealWindLimit,
            SeaPhenomenonKind.Bioluminescence => frame.NightFactor >= BloomNightThreshold && frame.WaveRms <= BloomWaveLimit,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
