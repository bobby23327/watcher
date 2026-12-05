using Godot;
using System;
using System.Collections.Generic;

public enum StormCellStart { Forming, Mature }

public partial class Weather
{
    // The process always keeps its own cell in addition to these independently leased systems.
    public const int MaxEventStorms = 4;
    private int _rainEventId;
    public int EventStormCount => _stormEvents.Count;
    private readonly List<StormEvent> _stormEvents = new(MaxEventStorms);
    private readonly StormOutflow[] _stormOutflows = new StormOutflow[MaxEventStorms];
    private readonly StormNeighborUniforms _stormNeighbors = new();
    private readonly Vector4[] _nearbyShowers = new Vector4[MaxEventStorms];
    private bool HasConvectiveCells => _stormEvents.Count > 0 || _cloudWind?.HasCell == true;
    private bool NaturalWindVaries => !_atmosphere.OverridesWind
        && (RegionalClimateWindWeight > 0f || CloudWallStrength > 0f || HasConvectiveCells);
    internal bool HasSpatialWind => NaturalWindVaries || (_influences.HasWind && _influences.HasLocalAir);
    internal bool NaturalSpatialWindOnly => NaturalWindVaries && !_influences.HasWind;

    public HorizontalWind WindAt(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        var reading = EscalateWind(BlendRegionalClimateWind(_atmosphere.Current.Wind, worldPosition));
        var wind = new HorizontalWind(reading.FromDegrees, reading.Speed);
        if (NaturalWindVaries)
            wind = ApplyCloudWallWind(ApplyConvectiveWind(wind, worldPosition), worldPosition);
        return _influences.HasWind ? _influences.SampleWind(wind, worldPosition) : wind;
    }

    private HorizontalWind ApplyConvectiveWind(HorizontalWind wind, Vector3 position)
    {
        if (!HasConvectiveCells || _atmosphere.OverridesWind) return wind;
        var pointKm = CoastalLayout.Horizontal(position) * WeatherKilometresPerMetre;
        return OutflowsAt(pointKm).Apply(wind);
    }

    private HorizontalWind ApplyCloudWallWind(HorizontalWind wind, Vector3 position)
    {
        if (_wall == null) return wind;
        var sample = _atmosphere.OverridesWind ? _atmosphere.Current.Wind :
            _wall.SampleWind(new(wind.FromDegrees, wind.Speed), (double)position.X + _voyageOrigin.X,
                (double)position.Z + _voyageOrigin.Y);
        return new(sample.FromDegrees, sample.Speed);
    }

    internal bool WindVariesWithin(Vector2 center, float radiusMetres)
    {
        if (!center.IsFinite()) throw new ArgumentOutOfRangeException(nameof(center));
        if (!float.IsFinite(radiusMetres) || radiusMetres < 0f) throw new ArgumentOutOfRangeException(nameof(radiusMetres));
        if (_influences.LocalWindCanReach(center, radiusMetres)) return true;
        if (!NaturalWindVaries) return false;
        if (_wall != null && _wall.WindCanReach((double)center.X + _voyageOrigin.X,
                (double)center.Y + _voyageOrigin.Y, radiusMetres)) return true;
        if (HasConvectiveCells)
        {
            var centerKm = center * WeatherKilometresPerMetre;
            float radiusKm = radiusMetres * WeatherKilometresPerMetre;
            if (_cloudWind.OutflowCanReach(centerKm, radiusKm)) return true;
            foreach (var storm in _stormEvents)
                if (storm.Cloud.OutflowCanReach(centerKm, radiusKm)) return true;
        }
        return ClimateWindVariesWithin(center, radiusMetres);
    }

    private sealed class StormEvent(Weather owner, CloudWind cloud, StormDischarges discharges, double seconds, int rainId,
        int? climateWindowIndex) : IDisposable
    {
        internal readonly CloudWind Cloud = cloud;
        internal readonly StormDischarges Discharges = discharges;
        internal readonly int RainId = rainId;
        internal readonly bool IsClimateManaged = climateWindowIndex.HasValue;
        internal readonly int ClimateWindowIndex = climateWindowIndex.GetValueOrDefault(-1);
        internal double Remaining = seconds;
        public void Dispose()
        {
            if (IsInstanceValid(owner)) owner.ReleaseEventCell(this);
        }
    }

    public IDisposable SpawnStormCell(WeatherCellKind kind, Vector2 centerMeters, double durationSeconds, int seed,
        StormCellStart start = StormCellStart.Forming)
    {
        if (!Enum.IsDefined(kind) || kind == WeatherCellKind.None) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!centerMeters.IsFinite()) throw new ArgumentOutOfRangeException(nameof(centerMeters));
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        if (!Enum.IsDefined(start)) throw new ArgumentOutOfRangeException(nameof(start));
        int replacement = _stormEvents.Count == MaxEventStorms ? ClimateStormToReplace() : -1;
        if (replacement < 0 && _stormEvents.Count == MaxEventStorms)
            throw new InvalidOperationException($"A station supports {MaxEventStorms} concurrent gameplay storms.");
        var cell = new CloudWind(BackgroundAir);
        cell.SetCourse(CellPreset(kind), RegionalAir, centerMeters * WeatherKilometresPerMetre, 0, 0, seed,
            mature: start == StormCellStart.Mature, lifetime: durationSeconds);
        var storm = CreateEventStorm(cell, durationSeconds, seed);
        if (replacement >= 0) _stormEvents.RemoveAt(replacement);
        int firstClimate = _stormEvents.FindIndex(static existing => existing.IsClimateManaged);
        _stormEvents.Insert(firstClimate >= 0 ? firstClimate : _stormEvents.Count, storm);
        if (replacement >= 0) PublishEventCells();
        else RefreshCell();
        return storm;
    }

    private StormEvent CreateEventStorm(CloudWind cloud, double remaining, int seed, int? climateWindowIndex = null)
    {
        var discharges = CreateDischarges();
        discharges.Reseed(seed);
        return new(this, cloud, discharges, remaining, checked(++_rainEventId), climateWindowIndex);
    }

    private int ClimateStormToReplace()
    {
        var observerKm = CoastalLayout.Horizontal(RainObserverPosition) * WeatherKilometresPerMetre;
        int best = -1;
        float farthest = 0f;
        for (int i = 0; i < _stormEvents.Count; i++)
        {
            var storm = _stormEvents[i];
            if (!storm.IsClimateManaged) continue;
            if (storm.Cloud.IsDissipating) return i;
            float distance = storm.Cloud.CenterKm.DistanceSquaredTo(observerKm);
            if (best >= 0 && distance <= farthest) continue;
            best = i;
            farthest = distance;
        }
        return best;
    }

    private void ReleaseEventCell(StormEvent storm)
    {
        if (_stormEvents.Remove(storm) && IsInsideTree()) PublishEventCells();
    }

    private void ExpireEventCells()
    {
        // ConditionsChanged can release other leases. Finish modifying the collection before publishing.
        if (_stormEvents.RemoveAll(static storm => storm.Remaining <= 0) != 0) PublishEventCells();
    }

    private void PublishEventCells()
    {
        RefreshCell();
        PresentDischarges();
    }

    private bool HasSupercell()
    {
        if (_cloudWind.Preset == WeatherPreset.Supercell) return true;
        foreach (var storm in _stormEvents)
            if (storm.Cloud.Preset == WeatherPreset.Supercell) return true;
        return false;
    }

    private void PublishStormNeighbors()
    {
        int count = 0;
        for (int i = 1; i < _stormEvents.Count; i++) _stormNeighbors.Set(count++, _stormEvents[i].Cloud);
        if (_stormEvents.Count > 0 && _cloudWind.HasCell) _stormNeighbors.Set(count++, _cloudWind);
        _stormNeighbors.Publish(_air.Clouds, count);
    }

    private StormOutflow OutflowsAt(Vector2 pointKm, CloudWind excluded = null)
    {
        var field = _cloudWind == excluded ? default : _cloudWind.OutflowAt(pointKm);
        foreach (var storm in _stormEvents)
            if (storm.Cloud != excluded) field = field.Add(storm.Cloud.OutflowAt(pointKm));
        return field;
    }

    private AirConditions SteeringAt(CloudWind cloud, AirConditions air, StormOutflow flow, bool climateManaged = false)
    {
        var center = cloud.CenterKm / WeatherKilometresPerMetre;
        var position = new Vector3(center.X, 0f, center.Y);
        var background = air.Wind;
        if (climateManaged)
        {
            var local = BlendRegionalClimateWind(air.Reading.Wind, position);
            background = new(local.FromDegrees, local.Speed);
        }
        var wind = ApplyCloudWallWind(flow.Apply(background), position);
        return new(wind.FromDegrees, wind.Speed, air.RainRate);
    }

    private void AdvanceConvectiveWinds(AirConditions background, float delta)
    {
        if (_stormEvents.Count == 0 && (CloudWallStrength <= 0f || !_cloudWind.HasCell))
        {
            _cloudWind.Advance(background, delta);
            return;
        }
        // All cells see the same previous fronts. Updating one cannot change a later cell's input this step.
        var flow = _cloudWind.HasCell ? OutflowsAt(_cloudWind.CenterKm, _cloudWind) : default;
        for (int i = 0; i < _stormEvents.Count; i++)
            _stormOutflows[i] = OutflowsAt(_stormEvents[i].Cloud.CenterKm, _stormEvents[i].Cloud);
        var regional = RegionalAir;
        var steering = _cloudWind.HasCell ? SteeringAt(_cloudWind, background, flow) : background;
        _cloudWind.Advance(steering, delta, flow.Tendency);
        for (int i = 0; i < _stormEvents.Count; i++)
        {
            var storm = _stormEvents[i];
            var disturbance = _stormOutflows[i];
            storm.Cloud.Advance(SteeringAt(storm.Cloud, regional, disturbance, storm.IsClimateManaged), delta, disturbance.Tendency);
        }
    }

    private float ConvectiveRainAt(Vector3 pointKm, Vector2 wind)
    {
        float rate = _cloudWind.CellRainAt(pointKm, wind);
        foreach (var storm in _stormEvents) rate = Mathf.Max(rate, storm.Cloud.CellRainAt(pointKm, wind));
        return rate;
    }

    private CloudWind ShowerAt(Vector3 pointKm, float actualRate)
    {
        CloudWind primary = null;
        float nearby = -1f;
        var wind = RegionalAir.Velocity;
        if (_cloudWind.Preset == WeatherPreset.Thundershower) SelectNearShower(_cloudWind, pointKm, wind, ref primary, ref nearby);
        foreach (var storm in _stormEvents)
            if (storm.Cloud.Preset == WeatherPreset.Thundershower) SelectNearShower(storm.Cloud, pointKm, wind, ref primary, ref nearby);
        return primary != null && primary.ShowerRainAt(pointKm, wind) == actualRate ? primary : null;
    }

    private static void SelectNearShower(CloudWind cell, Vector3 eye, Vector2 wind, ref CloudWind nearest, ref float strength)
    {
        float local = cell.ShowerRainAt(eye, wind);
        // A dry camera can still see the wet side of the column inside its fog volume.
        if (local <= 0f) local = -1f / (1f + cell.ShowerRainAt(eye, wind, LayeredRain.ShowerViewKm));
        if (nearest == null || local > strength) { nearest = cell; strength = local; }
    }

    private void ApplyLocalShowers(CloudWind primary, Vector3 eye, float rate)
    {
        Vector2 wind = RegionalAir.Velocity;
        Rain.SetLocalShower(primary, eye, rate, wind);
        int count = 0;
        AddNearShower(_cloudWind, primary, eye * WeatherKilometresPerMetre, wind, ref count);
        foreach (var storm in _stormEvents)
            AddNearShower(storm.Cloud, primary, eye * WeatherKilometresPerMetre, wind, ref count);
        Rain.SetNeighborShowers(_nearbyShowers, count);
    }

    private void AddNearShower(CloudWind cell, CloudWind primary, Vector3 eyeKm, Vector2 wind, ref int count)
    {
        if (cell == primary || cell.Preset != WeatherPreset.Thundershower ||
            cell.ShowerRainAt(eyeKm, wind, LayeredRain.ShowerViewKm) <= 0f) return;
        var center = cell.CenterKm / WeatherKilometresPerMetre;
        _nearbyShowers[count++] = new(center.X, center.Y, cell.ShowerPeakRain * 0.01f, 0f);
    }
}
