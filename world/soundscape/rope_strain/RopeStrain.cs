using Godot;
using System;

public partial class RopeStrain : Node3D, IEnvironmentPlayback, IWindReceiver
{
    public const string RiderGroup = CoastalRopeBridge.RiderGroup;
    public const float DiscoveryInterval = 0.5f;
    public const float ContactBelowDeck = 0.34f;
    public const float AirborneSpeed = 1.05f;
    public const float MinHorizontalSpan = 0.2f;
    public const float MinGustSpeed = 0.095f;
    public const float FullGustSpeed = 1.15f;
    public static readonly Vector2 GustGainDb = new Vector2(-6.0f, -0.8f);
    public static readonly Vector2 WindStartDelay = new Vector2(2.1f, 4.6f);
    public static readonly Vector2 FairWindInterval = new Vector2(8.5f, 19.0f);
    public static readonly Vector2 StormWindInterval = new Vector2(3.8f, 10.5f);
    public static readonly Vector2 WindStrainSection = new Vector2(0.2f, 0.84f);
    public static readonly Vector2 PlankLoadGainDb = new Vector2(-3.2f, -0.5f);
    public const float LoadedRopeChance = 0.28f;
    public const float LoadGainDb = 2.4f;
    public const float TeleportDistance = 4.0f;
    [ExportGroup("Deck contact")]
    [Export(PropertyHint.Range, "0.2,4.0,0.05,suffix:m")]
    public float ContactHalfWidth { get; set; } = 1.08f;
    [Export(PropertyHint.Range, "0.1,2.0,0.05,suffix:m")]
    public float ContactAboveDeck { get; set; } = 0.7f;
    [Export]
    public Vector2 StrainSpacingMetres { get; set; } = new Vector2(1.45f, 2.75f);
    private Timer _sampleClock;
    private StrainVoice _timber;
    private StrainVoice _hemp;
    private float _windSpeed = AirConditions.FairSpeed;
    private Func<float, Vector3> _sampleDeck;
    private CharacterBody3D _rider;
    private RandomNumberGenerator _random = new RandomNumberGenerator();
    private float _untilDiscovery = 0.0f;
    private float _untilGust = 0.0f;
    private float _distanceToRelease = 0.0f;
    private Vector2 _lastFoot = Vector2.Zero;
    private Vector3 _lastMidpoint = Vector3.Zero;
    private bool _hasMidpoint = false;
    private bool _loaded = false;
    private float _environmentRate = 1;
    private bool _gustVoice;
    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (_gustVoice) _hemp.StreamPaused = value == 0;
        }
    }

    public override void _Ready()
    {
        _sampleClock = GetNode<Timer>("LoadSampler");
        _timber = GetNode<StrainVoice>("Timber");
        _hemp = GetNode<StrainVoice>("Hemp");
        var host = GetParent();
        if (host is Window)
            return;
        if (host is not CoastalRopeBridge bridge)
            throw new InvalidOperationException("Rope strain requires a coastal bridge.");
        if (!(StrainSpacingMetres.X > 0.0f && StrainSpacingMetres.Y >= StrainSpacingMetres.X))
            throw new InvalidOperationException("Strain spacing must have a positive minimum and an ordered range.");
        _sampleDeck = bridge.SampleDeckPosition;
        _untilGust = InRange(WindStartDelay);
        if (DisplayServer.GetName() != "headless")
        {
            _sampleClock.Start();
        }
    }

    public Error SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        SetWind(state.DefaultWind());
        return Error.Ok;
    }

    public void SetWind(HorizontalWind wind)
    {
        if (_windSpeed == 0 && wind.Speed > 0) _untilGust = InRange(WindStartDelay);
        _windSpeed = wind.Speed;
    }

    private void SampleLoad()
    {
        var elapsed = (float)_sampleClock.WaitTime;
        Vector3 midpoint = _sampleDeck(0.5f);
        float windSeconds = elapsed * _environmentRate;
        if (_hasMidpoint && windSeconds > 0)
        {
            AdvanceGust(windSeconds, midpoint.DistanceTo(_lastMidpoint) / windSeconds);
        }
        _lastMidpoint = midpoint;
        _hasMidpoint = true;
        if (FindActiveRider(elapsed))
        {
            TrackCrossing();
        }
        else
        {
            _loaded = false;
        }
    }

    private bool FindActiveRider(float elapsed)
    {
        if (GodotObject.IsInstanceValid(_rider) && _rider.IsInGroup(RiderGroup) && _rider.IsInsideTree())
            return true;
        _loaded = false;
        _untilDiscovery -= elapsed;
        if (_untilDiscovery <= 0.0f)
        {
            _untilDiscovery = DiscoveryInterval;
            _rider = GetTree().GetFirstNodeInGroup(RiderGroup) as CharacterBody3D;
        }
        return GodotObject.IsInstanceValid(_rider) && _rider.IsInsideTree() && _rider.IsInGroup(RiderGroup);
    }

    private void TrackCrossing()
    {
        Vector3 start = _sampleDeck(0.0f);
        Vector3 end = _sampleDeck(1.0f);
        var chord = Horizontal(end - start);
        if (chord.LengthSquared() < MinHorizontalSpan * MinHorizontalSpan)
        {
            GD.PushError("Rope bridge span endpoints must have distinct horizontal positions.");
            _sampleClock.Stop();
            return;
        }
        var foot = _rider.GlobalPosition;
        var fraction = Horizontal(foot - start).Dot(chord) / chord.LengthSquared();
        if (fraction < 0.0f || fraction > 1.0f)
        {
            _loaded = false;
            return;
        }
        Vector3 deck = _sampleDeck(fraction);
        var offset = foot - deck;
        if (!HasContact(offset))
        {
            _loaded = false;
            return;
        }
        AccumulateLoad(Horizontal(foot), deck, fraction);
    }

    private bool HasContact(Vector3 offset)
    {
        if (Horizontal(offset).LengthSquared() > ContactHalfWidth * ContactHalfWidth)
            return false;
        if (offset.Y < -ContactBelowDeck || offset.Y > ContactAboveDeck)
            return false;
        return _rider.IsOnFloor() || Mathf.Abs(_rider.Velocity.Y) < AirborneSpeed;
    }

    private void AccumulateLoad(Vector2 foot, Vector3 deck, float fraction)
    {
        var travel = foot.DistanceTo(_lastFoot);
        if (!_loaded || travel > TeleportDistance)
        {
            _distanceToRelease = 0.0f;
        }
        else
        {
            _distanceToRelease -= travel;
        }
        _lastFoot = foot;
        _loaded = true;
        if (_distanceToRelease <= 0.0f)
        {
            var loadLevelDb = InRange(PlankLoadGainDb) + Mathf.Sin(Mathf.Pi * fraction) * LoadGainDb;
            _timber.ReleaseAt(deck, loadLevelDb);
            if (_random.Randf() < LoadedRopeChance)
            {
                PlayHemp(deck, loadLevelDb, false);
            }
            _distanceToRelease = InRange(StrainSpacingMetres);
        }
    }

    private void AdvanceGust(float elapsed, float deckSpeed)
    {
        if (_windSpeed == 0)
            return;
        _untilGust -= elapsed;
        if (_untilGust > 0.0f || deckSpeed < MinGustSpeed)
            return;
        float gale = Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, _windSpeed);
        _untilGust = InRange(FairWindInterval.Lerp(StormWindInterval, gale));
        Vector3 strainedPoint = _sampleDeck(InRange(WindStrainSection));
        var pressure = Mathf.Clamp(deckSpeed / FullGustSpeed, 0.0f, 1.0f);
        PlayHemp(strainedPoint, Mathf.Lerp(GustGainDb.X, GustGainDb.Y, pressure), true);
    }

    private void PlayHemp(Vector3 point, float gainDb, bool gust)
    {
        if (_hemp.Playing) return;
        _gustVoice = gust;
        _hemp.StreamPaused = false;
        _hemp.ReleaseAt(point, gainDb);
    }

    private float InRange(Vector2 bounds)
    {
        return _random.RandfRange(bounds.X, bounds.Y);
    }

    private Vector2 Horizontal(Vector3 point)
    {
        return new Vector2(point.X, point.Z);
    }
}
