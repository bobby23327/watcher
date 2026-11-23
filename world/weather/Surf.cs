using Godot;
using System;

[Tool]
public partial class Surf : MultiMeshInstance3D, IEnvironmentPlayback
{
    public const int MainImpacts = 24;
    public const int SkerryImpacts = 12;
    public const int BreakerSites = MainImpacts + SkerryImpacts;
    public static readonly float BeachEastBound = Mathf.DegToRad(84.0f);
    public static readonly float BeachWestBound = Mathf.DegToRad(142.0f);
    public const float WaveToeRadius = 1.035f;
    public const int SpraySheetsPerImpact = 14;
    public const int SurfSeed = 12349;

    private const float ImpactSampleInterval = 1.0f / 15.0f;
    private const float MaxSampleGap = 0.4f;
    public float EnvironmentRate { private get; set; } = 1;
    private const float OffshoreProbeMeters = 2.5f;
    private const float NormalBearingStep = 0.02f;
    private const float RearmRiseSpeed = 0.08f;
    private const float MinimumImpactInterval = 0.8f;
    private const float CliffSearchMeters = 8.0f;
    private const float JetClearanceMeters = 0.45f;
    private const float MinimumCliffSlope = 0.65f;
    private const float MinimumToeHeightRatio = -0.12f;
    private const float ShelterFloor = 0.18f;
    private static readonly Vector2 RiseThresholdMps = new(0.32f, 0.62f);
    private static readonly Vector2 LaunchSpeedRange = new(2.9f, 9.0f);
    private enum ImpactPhase { MissingRock, Unobserved, Armed, Discharged }
    private sealed class ImpactSite
    {
        public Vector2 Position;
        public Vector2 Seaward;
        public float PreviousHeight;
        public float LaunchSpeed;
        public float LastImpact = -MinimumImpactInterval;
        public ImpactPhase Phase;
    }

    private readonly ImpactSite[] _sites = new ImpactSite[BreakerSites];
    private readonly Vector2[] _waterlines = new Vector2[BreakerSites];
    private readonly float[] _sheetSeeds = new float[BreakerSites * SpraySheetsPerImpact];
    private Func<Vector2, float> _heightAt;
    private Vector2 _swellDirection;
    private float _lastObservation;
    private ShaderMaterial _spray;
    private ShoreImpactWash _wash;
    private readonly ShoreRockFilm _runup = new();
    private ShoreFilmReceiver[] _cliffs = Array.Empty<ShoreFilmReceiver>();
    public Texture2D WashTexture => _wash.Texture;

    public override void _Ready()
    {
        _spray = (ShaderMaterial)MaterialOverride;
        _wash = new ShoreImpactWash();
        _spray.SetShaderParameter("sheets_per_impact", SpraySheetsPerImpact);
        var mist = new MultiMesh();
        mist.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        mist.UseCustomData = true;
        mist.Mesh = new QuadMesh();
        mist.InstanceCount = BreakerSites * SpraySheetsPerImpact;
        var random = new RandomNumberGenerator();
        random.Seed = (ulong)SurfSeed;
        for (int site = 0; site < BreakerSites; site++)
        {
            PlaceBreaker(mist, site, random);
        }
        Multimesh = mist;
    }

    public void BindRockFaces(MeshInstance3D mainCliff, MeshInstance3D skerry)
    {
        if (_cliffs.Length > 0 || mainCliff == skerry)
            throw new InvalidOperationException("Each cliff surface must be bound exactly once.");
        var coastFromWorld = GlobalTransform.AffineInverse();
        _cliffs = [new(mainCliff, coastFromWorld), new(skerry, coastFromWorld)];
        foreach (var cliff in _cliffs)
            cliff.Attach();
        PresentWetRock(_lastObservation, ImpactSampleInterval);
    }

    private void PresentWetRock(float clock, float interval)
    {
        foreach (var cliff in _cliffs)
            cliff.Present(_runup.Volume, clock, interval);
    }

    public override void _EnterTree()
    {
        foreach (var cliff in _cliffs)
            cliff.Attach();
    }

    public override void _ExitTree()
    {
        foreach (var cliff in _cliffs)
            cliff.Detach();
        if (_wash != null)
            Settle(_lastObservation);
    }

    public override void _PhysicsProcess(double delta)
    {
        var space = GetWorld3D().DirectSpaceState;
        for (int i = 0; i < _sites.Length; i++)
            AnchorToRock(space, i);
        SetPhysicsProcess(false);
    }

    private void AnchorToRock(PhysicsDirectSpaceState3D space, int index)
    {
        var site = _sites[index];
        var center = new Vector3(site.Position.X, 0.0f, site.Position.Y);
        var seaward = new Vector3(site.Seaward.X, 0.0f, site.Seaward.Y);
        var reach = seaward * CliffSearchMeters;
        using var query = PhysicsRayQueryParameters3D.Create(ToGlobal(center + reach), ToGlobal(center - reach));
        var hit = space.IntersectRay(query);
        if (hit.Count == 0 || hit["collider"].AsGodotObject() is not StaticBody3D)
            return;
        var face = GlobalBasis.Inverse() * hit["normal"].AsVector3();
        var horizontal = new Vector2(face.X, face.Z);
        if (horizontal.Length() < MinimumCliffSlope)
            return;
        var outward = horizontal.Normalized();
        var rock = ToLocal(hit["position"].AsVector3());
        site.Position = new Vector2(rock.X, rock.Z) + outward * JetClearanceMeters;
        site.Seaward = outward;
        site.Phase = ImpactPhase.Unobserved;
        AlignSheets(index, center, new Vector3(outward.X, 0.0f, outward.Y));
    }

    private void AlignSheets(int index, Vector3 oldCenter, Vector3 outward)
    {
        var tangent = Vector3.Up.Cross(outward);
        var frame = new Basis(tangent, Vector3.Up, outward);
        var toe = new Vector3(_sites[index].Position.X, 0.0f, _sites[index].Position.Y);
        for (int sheet = 0; sheet < SpraySheetsPerImpact; sheet++)
        {
            int slot = index * SpraySheetsPerImpact + sheet;
            float spread = (Multimesh.GetInstanceTransform(slot).Origin - oldCenter).Dot(tangent);
            Multimesh.SetInstanceTransform(slot, new Transform3D(frame, toe + tangent * spread));
        }
    }

    public void BindOcean(Func<Vector2, float> heightAt, Vector2 wind)
    {
        ArgumentNullException.ThrowIfNull(heightAt);
        if (!wind.IsNormalized())
            throw new ArgumentException("Impact spray requires a unit wind direction.", nameof(wind));
        _heightAt = heightAt;
        _swellDirection = wind;
        SetAirVelocity(wind * 4f);
    }

    public void SetAirVelocity(Vector2 velocity) => _spray.SetShaderParameter("air_velocity", velocity);

    public void UpdateSeaState(float clock, float scaleFactor, Vector2 blend)
    {
        foreach (var cliff in _cliffs)
            cliff.SetClock(clock);
        _spray.SetShaderParameter("wave_clock", clock);
        _spray.SetShaderParameter("activity", 1.0f - blend.Y);
        if (blend.Y >= 0.99f)
        {
            if (Visible)
                Settle(clock);
            Visible = false;
            return;
        }
        Visible = true;
        float interval = clock - _lastObservation;
        if (interval < ImpactSampleInterval)
            return;
        SampleShoreline(clock, interval, scaleFactor, blend.X);
    }

    private void SampleShoreline(float clock, float interval, float scaleFactor, float storm)
    {
        if (_heightAt == null)
            throw new InvalidOperationException("Bind the ocean surface before sampling shoreline impacts.");
        _lastObservation = clock;
        _spray.SetShaderParameter("observation_period", new Vector2(clock, interval));
        _wash.Begin();
        for (int site = 0; site < _sites.Length; site++)
        {
            ObserveImpact(site, clock, interval, scaleFactor, storm);
            var impact = _sites[site];
            _wash.Deposit(impact.Position, impact.Seaward, clock - impact.LastImpact, impact.LaunchSpeed);
        }
        _runup.Advance(clock, interval, _waterlines, _wash);
        PresentWetRock(clock, interval);
        _wash.Publish();
        _spray.SetShaderParameter("shore_waterlines", _waterlines);
    }

    private void Settle(float clock)
    {
        _runup.Clear();
        PresentWetRock(clock, ImpactSampleInterval);
        _wash.Begin();
        _wash.Publish();
        _lastObservation = clock;
        for (int i = 0; i < _sites.Length; i++)
        {
            var site = _sites[i];
            if (site.Phase == ImpactPhase.MissingRock)
                continue;
            site.Phase = ImpactPhase.Unobserved;
            site.LaunchSpeed = 0.0f;
            site.LastImpact = clock - MinimumImpactInterval;
            EmitImpact(i, clock, 0.0f, 0.0f);
        }
    }

    private void ObserveImpact(int index, float clock, float interval, float swellScale, float storm)
    {
        var site = _sites[index];
        if (site.Phase == ImpactPhase.MissingRock)
            return;
        float height = _heightAt(site.Position);
        _waterlines[index] = new Vector2(site.Phase == ImpactPhase.Unobserved ? height : site.PreviousHeight, height);
        float rise = (height - site.PreviousHeight) / interval;
        site.PreviousHeight = height;
        if (site.Phase == ImpactPhase.Unobserved || interval > MaxSampleGap * Mathf.Max(1, EnvironmentRate) || rise < RearmRiseSpeed)
        {
            site.Phase = ImpactPhase.Armed;
            return;
        }
        if (site.Phase != ImpactPhase.Armed || clock - site.LastImpact < MinimumImpactInterval)
            return;
        float threshold = Mathf.Lerp(RiseThresholdMps.X, RiseThresholdMps.Y, storm);
        if (rise < threshold || height < MinimumToeHeightRatio * swellScale)
            return;
        float head = _heightAt(site.Position + site.Seaward * OffshoreProbeMeters) - height;
        float exposure = ExposureToSwell(site.Seaward, head);
        if (exposure < ShelterFloor)
            return;
        float speed = LaunchSpeedRange.X + (rise + Mathf.Max(head, 0.0f)) * (0.9f + exposure);
        StrikeRock(index, clock, height, Mathf.Min(speed, LaunchSpeedRange.Y));
    }

    private void StrikeRock(int index, float clock, float height, float speed)
    {
        var site = _sites[index];
        site.LaunchSpeed = speed;
        var rock = site.Position - site.Seaward * JetClearanceMeters;
        _runup.Strike(index, rock, site.Seaward, clock, height, site.LaunchSpeed);
        EmitImpact(index, clock, height, site.LaunchSpeed);
        site.LastImpact = clock;
        site.Phase = ImpactPhase.Discharged;
    }

    private float ExposureToSwell(Vector2 outward, float offshoreHead)
    {
        float exposure = Mathf.Max(0.0f, -_swellDirection.Dot(outward));
        return Mathf.Max(exposure, Mathf.SmoothStep(-0.05f, 0.42f, offshoreHead));
    }

    private void EmitImpact(int site, float clock, float height, float launchSpeed)
    {
        for (int sheet = 0; sheet < SpraySheetsPerImpact; sheet++)
        {
            int index = site * SpraySheetsPerImpact + sheet;
            Multimesh.SetInstanceCustomData(index, new Color(clock, height, launchSpeed, _sheetSeeds[index]));
        }
    }

    private void PlaceBreaker(MultiMesh mist, int site, RandomNumberGenerator random)
    {
        bool skerry = site >= MainImpacts;
        float bearing = ImpactBearing(site, random.RandfRange(0.25f, 0.75f));
        var center = CoastPoint(bearing, skerry, 0.0f);
        var tangent = (CoastPoint(bearing + NormalBearingStep, skerry, 0.0f) - CoastPoint(bearing - NormalBearingStep, skerry, 0.0f)).Normalized();
        var seaward = Vector3.Up.Cross(tangent).Normalized();
        _sites[site] = new ImpactSite { Position = new(center.X, center.Z), Seaward = new(seaward.X, seaward.Z) };
        var orientation = new Basis(-tangent, Vector3.Up, seaward);
        for (int sheet = 0; sheet < SpraySheetsPerImpact; sheet++)
        {
            float angle = bearing + random.RandfRange(-0.055f, 0.055f);
            var point = CoastPoint(angle, skerry, random.RandfRange(0.0f, 0.75f));
            int index = site * SpraySheetsPerImpact + sheet;
            mist.SetInstanceTransform(index, new Transform3D(orientation, point));
            _sheetSeeds[index] = random.Randf();
            mist.SetInstanceCustomData(index, new Color(0.0f, 0.0f, 0.0f, _sheetSeeds[index]));
        }
    }

    private float ImpactBearing(int site, float jitter)
    {
        if (site >= MainImpacts)
            return Mathf.Tau * (site - MainImpacts + jitter) / SkerryImpacts;
        // Swash sheets run up the sand. Tall impact plumes belong on the exposed rock arc.
        return Mathf.Lerp(BeachWestBound, Mathf.Tau + BeachEastBound, (site + jitter) / MainImpacts);
    }

    private Vector3 CoastPoint(float angle, bool isSkerry, float runout)
    {
        var direction = Vector2.FromAngle(angle);
        Vector2 offset;
        if (isSkerry)
        {
            var skerryEdge = direction * SatelliteLandform.Radii;
            offset = skerryEdge * WaveToeRadius / SatelliteLandform.Outline(skerryEdge) + direction * runout;
            return CoastalLayout.SatelliteOrigin + new Vector3(offset.X, 0, offset.Y);
        }
        var edge = direction * SiteLayout.IslandRadii;
        offset = edge * WaveToeRadius / SiteLayout.FootprintRadius(edge) + direction * runout;
        if (offset.X < -20.0f)
        {
            offset.X += 5.5f * Mathf.Exp(-Mathf.Pow((offset.Y - 2.0f) / 4.2f, 2.0f));
        }
        return new Vector3(offset.X, 0, offset.Y);
    }
}
