using Godot;
using System;
using System.Globalization;
using Watcher.Domain.Acoustics;

internal enum ClimateInstrumentKind
{
    WindShearAnemometer,
    BarographConsole,
    CoastalHydrographWinch,
}

internal readonly record struct ClimateInstrumentSpec(
    string FactId,
    string SourceId,
    string StationCode,
    ClimateInstrumentKind Kind,
    float AimHeight,
    Vector3 LightOffset,
    float RotationY,
    string ExtractAudioPath);

internal sealed partial class EvacuationClimateInstrument : Node3D
{
    private const float ActiveRangeSquared = 95f * 95f;
    private const float WindSampleSeconds = 0.5f;
    private const float BasePressureHpa = 1004f;
    private const float MaxWallPressureDropHpa = 24f;
    private const float WallPressureInfluenceMeters = 22000f;
    private const float MinRotorRate = 1.2f;
    private const float MaxRotorRate = 14.0f;
    private const float RotorSpeedFactor = 0.45f;
    private static readonly Color ReadyLightColor = new(1.0f, 0.72f, 0.32f);

    private ClimateInstrumentSpec _spec;
    private Node3D _canister;
    private Node3D _windRotor;
    private HandControl _dialControl;
    private OmniLight3D _beacon;
    private AudioStreamPlayer3D _extractSound;
    private string _loggedSummary;
    private float _windSampleElapsed;
    private float _cachedWindSpeed = HorizontalWind.FairSpeed;

    internal string FactId => _spec.FactId;
    internal string SourceId => _spec.SourceId;
    internal ClimateInstrumentKind Kind => _spec.Kind;
    internal bool IsExtracted { get; private set; }
    internal bool HasCanisterMounted => IsInstanceValid(_canister) && _canister.Visible;
    internal Vector3 AimPointWorld => GlobalPosition + Vector3.Up * _spec.AimHeight;

    internal string InteractionActionLabel() => _spec.Kind switch
    {
        ClimateInstrumentKind.WindShearAnemometer => ControlText.Local("提取风场数据", "Extract wind-shear data"),
        ClimateInstrumentKind.BarographConsole => ControlText.Local("提取气压数据", "Extract barograph data"),
        ClimateInstrumentKind.CoastalHydrographWinch => ControlText.Local("提取潮涌数据", "Extract hydrograph data"),
        _ => throw new ArgumentOutOfRangeException(nameof(_spec.Kind), _spec.Kind, null),
    };

    internal void Initialize(ClimateInstrumentSpec spec, InstrumentAssetCache assets, WatchStation station,
        EvacuationPhase phase, bool alreadyExtracted)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(station);
        if (!IsInsideTree()) throw new InvalidOperationException("Mount the climate instrument before initializing it.");
        _spec = spec;
        Name = $"EvacClimateInstrument_{spec.StationCode}";
        Rotation = new(0f, spec.RotationY, 0f);
        BuildVisuals(assets);
        BuildIndicatorAndAudio(assets, station.Audio);
        ApplyExtractedState(alreadyExtracted, station, phase, playFeedback: false);
    }

    internal string ApplyExtractedState(bool extracted, WatchStation station, EvacuationPhase phase, bool playFeedback)
    {
        ArgumentNullException.ThrowIfNull(station);
        string summary = FormatCompactReading(station);
        IsExtracted = extracted;
        if (extracted) _loggedSummary ??= summary;
        if (IsInstanceValid(_canister)) _canister.Visible = !extracted;
        if (IsInstanceValid(_dialControl)) _dialControl.SetDemand(extracted ? 1f : 0f);
        if (IsInstanceValid(_beacon)) _beacon.Visible = !extracted && phase == EvacuationPhase.RetrieveCores;
        if (playFeedback) PlayExtractionSound(station.Audio);
        return _loggedSummary ?? summary;
    }

    internal void StepVisuals(float delta, Vector3 viewerWorld, WatchStation station, EvacuationPhase phase, float pulse)
    {
        float distSq = GlobalPosition.DistanceSquaredTo(viewerWorld);
        StepRotor(delta, distSq, station);
        StepLight(distSq, phase, pulse);
    }

    internal string FormatCompactReading(WatchStation station)
    {
        bool zh = IsChinese();
        return _spec.Kind switch
        {
            ClimateInstrumentKind.WindShearAnemometer => FormatWindReading(station, zh),
            ClimateInstrumentKind.BarographConsole => FormatBarographReading(station, zh),
            ClimateInstrumentKind.CoastalHydrographWinch => FormatHydrographReading(station, zh),
            _ => throw new ArgumentOutOfRangeException(nameof(_spec.Kind), _spec.Kind, null),
        };
    }

    private void StepRotor(float delta, float distSq, WatchStation station)
    {
        if (!IsInstanceValid(_windRotor) || distSq > ActiveRangeSquared) return;
        _windSampleElapsed += delta;
        if (_windSampleElapsed >= WindSampleSeconds)
        {
            _windSampleElapsed %= WindSampleSeconds;
            _cachedWindSpeed = station.Ocean.SampleAt(GlobalPosition).WindSpeed;
        }
        float rate = Mathf.Clamp(MinRotorRate + _cachedWindSpeed * RotorSpeedFactor, MinRotorRate, MaxRotorRate);
        _windRotor.RotateY(rate * delta);
    }

    private void StepLight(float distSq, EvacuationPhase phase, float pulse)
    {
        if (!IsInstanceValid(_beacon)) return;
        bool ready = !IsExtracted && phase == EvacuationPhase.RetrieveCores && distSq <= ActiveRangeSquared;
        _beacon.Visible = ready;
        if (!ready) return;
        _beacon.LightColor = ReadyLightColor;
        _beacon.LightEnergy = 1.15f * pulse;
        _beacon.OmniRange = 3.8f;
    }

    private string FormatWindReading(WatchStation station, bool zh)
    {
        var air = station.Ocean.SampleAt(GlobalPosition);
        string dir = CompassLabel(air.WindFromDegrees, zh);
        string speed = air.WindSpeed.ToString("0.0", CultureInfo.InvariantCulture);
        return zh ? $"风速 {speed} m/s ({dir})" : $"Wind {speed} m/s ({dir})";
    }

    private string FormatBarographReading(WatchStation station, bool zh)
    {
        float pressure = SampleBarometricHpa(station);
        string value = pressure.ToString("0.0", CultureInfo.InvariantCulture);
        return zh ? $"气压 {value} hPa" : $"{value} hPa";
    }

    private string FormatHydrographReading(WatchStation station, bool zh)
    {
        float tide = station.Ocean.Sea != null ? station.Ocean.Sea.TideLevel : 0f;
        string sign = tide >= 0f ? "+" : "";
        string value = tide.ToString("0.0", CultureInfo.InvariantCulture);
        return zh ? $"潮位 {sign}{value} m" : $"Tide {sign}{value} m";
    }

    private float SampleBarometricHpa(WatchStation station)
    {
        float hpa = BasePressureHpa;
        if (station.Ocean.RegionalClimate != null)
            hpa = station.Ocean.SampleClimateAt(GlobalPosition).Synoptic.PressureHpa;
        if (station.Ocean.CloudWallActive)
        {
            float dist = Mathf.Clamp(station.Ocean.CloudWallDistanceAt(GlobalPosition), 0f, WallPressureInfluenceMeters);
            float proximity = 1f - dist / WallPressureInfluenceMeters;
            hpa -= MaxWallPressureDropHpa * (0.45f * proximity + 0.55f * proximity * proximity);
        }
        return Mathf.Clamp(hpa, 940f, 1040f);
    }

    private void PlayExtractionSound(ImmersionAudio audio)
    {
        if (!IsInstanceValid(_extractSound)) return;
        if (audio == null) { _extractSound.Play(); return; }
        _extractSound.Bus = audio.NearBus;
        audio.Voices.Play(_extractSound, AcousticVoiceClass.Focus);
        audio.CaptionKey("UI_CAPTION_EQUIPMENT_RESPONSE", _extractSound.GlobalPosition, AcousticCaptionPriority.Interaction);
    }

    private static string CompassLabel(float degrees, bool zh)
    {
        int index = Mathf.PosMod(Mathf.RoundToInt(degrees / 45f), 8);
        return zh
            ? index switch { 0 => "北风", 1 => "东北风", 2 => "东风", 3 => "东南风", 4 => "南风", 5 => "西南风", 6 => "西风", _ => "西北风" }
            : index switch { 0 => "N", 1 => "NE", 2 => "E", 3 => "SE", 4 => "S", 5 => "SW", 6 => "W", _ => "NW" };
    }

    private static bool IsChinese() => TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
}
