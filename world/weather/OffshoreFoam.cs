using Godot;
using System;

[Flags]
public enum OffshoreFoamCoverage { Disabled = 0, Near = 1, Far = 2, Both = Near | Far }

/// <summary>Advects voyage whitecaps in near and far grids fixed to the island's chart frame.</summary>
[Tool]
public partial class OffshoreFoam : Node
{
    internal const int Side = 192;
    internal const float CellMeters = 1.25f;
    internal const float NearCellMeters = 0.25f;
    internal const float WidthMeters = Side * CellMeters;
    private const float TickSeconds = 1f / FftSea.SnapshotHz;
    private static readonly StringName Previous = "previous_foam", Step = "step_seconds";
    private static readonly StringName[] VoyageInputs = ["voyage_open_water", "voyage_shelf_domain", "voyage_shelf_axes",
        "voyage_shelf", "squall", "anomaly", "wave_clock", "ocean_wind", "foam_drift_heading", "breakup"];
    private Ocean _ocean;
    private ShaderMaterial _water;
    private WaterContactCapture _capture;
    private WaveLevel _near, _far;
    private Shader _transport;
    private OffshoreFoamCoverage _coverage = OffshoreFoamCoverage.Both;
    private bool _contactsEnabled = true;
    private float _elapsed, _cadence;
    private ulong _lastUpdateFrame = ulong.MaxValue;

    public override void _Ready()
    {
        _ocean = GetParent<Ocean>();
        _water = (ShaderMaterial)_ocean.MaterialOverride;
        _transport = LoadWaveTransport();
        EnsureEnabledTargets();
    }

    public override void _ExitTree() => _contactOrderReady = false;

    internal static Shader LoadWaveTransport() => GD.Load<Shader>("res://world/weather/offshore_foam_transport.gdshader")
        ?? throw new InvalidOperationException("The offshore foam transport shader is missing.");

    internal void ConfigureLevels(OffshoreFoamCoverage coverage, bool contactsEnabled)
    {
        if (!Enum.IsDefined(coverage)) throw new ArgumentOutOfRangeException(nameof(coverage));
        if (_coverage == coverage && _contactsEnabled == contactsEnabled) return;
        _coverage = coverage;
        _contactsEnabled = contactsEnabled;
        if (_water == null) return;
        if (!UsesNear) ClearNear();
        if (!UsesFar) _far?.Clear(_water);
        ClearContactFilm();
        if (coverage == OffshoreFoamCoverage.Disabled) _elapsed = _cadence = 0f;
        EnsureEnabledTargets();
    }

    private bool UsesNear => (_coverage & OffshoreFoamCoverage.Near) != 0;
    private bool UsesFar => (_coverage & OffshoreFoamCoverage.Far) != 0;

    private void EnsureEnabledTargets()
    {
        if (UsesFar) _far ??= CreateWaveLevel("FarWave", CellMeters, "offshore_foam_domain", "offshore_foam_history");
        if (UsesNear)
        {
            _near ??= CreateWaveLevel("NearWave", NearCellMeters, "offshore_foam_near_domain", "offshore_foam_near_history");
            _bandTargets ??= CreateBandTargets();
        }
        if (_coverage == OffshoreFoamCoverage.Disabled || !_contactsEnabled) return;
        if (_capture == null)
        {
            _capture = new WaterContactCapture { Name = "ContactCapture" };
            AddChild(_capture);
        }
        // Shader loading and viewport creation belong to setup, before a contact first enters the published history.
        _capture.PrepareTargets();
        _contactTargets ??= CreateContactTargets();
    }

    private WaveLevel CreateWaveLevel(string name, float cellMeters, StringName domain, StringName history)
    {
        _contactOrderReady = false;
        return new(this, _transport, name, cellMeters, domain, history);
    }

    internal void Advance(Vector2 eye, float seconds, float frameSeconds)
    {
        if (_coverage == OffshoreFoamCoverage.Disabled || _ocean.HillMacroOnly) return;
        var farCenter = UsesFar ? _far.CenterAt(eye) : default;
        var nearCenter = UsesNear ? _near.CenterAt(eye) : default;
        if ((UsesFar && _far.IsDisjoint(farCenter)) || (!UsesFar && _near.IsDisjoint(nearCenter))) ResetHistory();
        else if (UsesNear && _near.IsDisjoint(nearCenter)) ClearNear();
        if (seconds <= 0f) return;
        if (frameSeconds > FoamTransport.MaxStepSeconds)
        {
            ResetHistory();
            return;
        }
        _elapsed += seconds;
        _cadence += seconds;
        ulong frame = Engine.GetProcessFrames();
        if (_cadence < TickSeconds || frame == _lastUpdateFrame) return;
        Publish(eye, nearCenter, farCenter);
        _cadence %= TickSeconds;
        _elapsed = 0f;
        _lastUpdateFrame = frame;
    }

    private void Publish(Vector2 eye, Vector2 nearCenter, Vector2 farCenter)
    {
        var nearBefore = _near?.Current ?? default;
        var farBefore = _far?.Current ?? default;
        float captureRadius = 0.5f * Side * (UsesFar ? CellMeters : NearCellMeters);
        bool occupied = _contactsEnabled && _capture.Prepare(_ocean, eye, captureRadius);
        bool contactOrbits = occupied || _contactHistory != null;
        if (UsesFar) _far.Advance(_water, farCenter, _elapsed, default, contactOrbits);
        if (UsesNear)
        {
            _near.Advance(_water, nearCenter, _elapsed, farBefore, contactOrbits);
            AdvanceBandFilms(_near.Current.Domain);
        }
        UpdateContactFilm(occupied, nearBefore, farBefore);
    }

    internal void ResetHistory()
    {
        _elapsed = _cadence = 0f;
        _far?.Clear(_water);
        ClearNear();
        ClearContactFilm();
    }
}
