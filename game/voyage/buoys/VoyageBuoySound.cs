using Godot;
using System;
using System.IO;

internal sealed class VoyageBuoySamples
{
    internal AudioStream Bell { get; } = Load("bell_strike");
    internal AudioStream Horn { get; } = Load("air_horn");
    internal AudioStream Intake { get; } = Load("air_intake");
    internal AudioStream Drum { get; } = Load("drum_impact");
    internal AudioStream Chain { get; } = Load("chain_load");
    internal AudioStream Rubber { get; } = Load("fender_rub");

    private static AudioStream Load(string name)
    {
        string path = $"res://game/voyage/buoys/audio/{name}.wav";
        return GD.Load<AudioStream>(path) ?? throw new InvalidDataException($"Cannot load buoy sound '{path}'.");
    }
}

internal sealed class VoyageBuoySound
{
    private const float MaxClapperAngle = 0.39f;
    private readonly Node3D _body;
    private readonly VoyageBuoyKind _kind;
    private readonly VoyageBuoyVisuals _visuals;
    private readonly AudioStreamPlayer3D _primary, _secondary, _contact;
    private bool _sampled;
    private float _height, _heaveSpeed, _tilt, _clapperAngle, _clapperSpeed, _lastTension;
    private float _nextPrimary, _nextSecondary, _nextContact;

    internal VoyageBuoySound(Node3D body, VoyageBuoyKind kind, VoyageBuoySamples bank,
        VoyageBuoyVisuals visuals, StringName bus)
    {
        _body = body;
        _kind = kind;
        _visuals = visuals;
        (_primary, _secondary, _contact) = kind switch
        {
            VoyageBuoyKind.BellLight => (Voice("BellVoice", bank.Bell, 450f, 32f, bus, 2), null, null),
            VoyageBuoyKind.WhistleSpar => (Voice("HornVoice", bank.Horn, 420f, 42f, bus),
                Voice("IntakeVoice", bank.Intake, 44f, 5f, bus), null),
            VoyageBuoyKind.MooringDrum => (Voice("DrumVoice", bank.Drum, 62f, 8f, bus),
                Voice("ChainVoice", bank.Chain, 50f, 7f, bus), Voice("FenderVoice", bank.Rubber, 23f, 3f, bus)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal float RangeMeters => _primary.MaxDistance;
    internal void Stop()
    {
        _sampled = false;
        if (_primary.Playing) _primary.Stop();
        if (_secondary is { Playing: true }) _secondary.Stop();
        if (_contact is { Playing: true }) _contact.Stop();
    }

    internal void Advance(float delta, bool deadCalm, Vector2 wind, Vector3 listener, SurveyBoat boat, float tension, float time)
    {
        float height = _body.GlobalPosition.Y;
        float tilt = _body.GlobalBasis.X.Y;
        if (!_sampled)
        {
            _sampled = true;
            _height = height;
            _tilt = tilt;
            _heaveSpeed = 0f;
            _clapperAngle = _clapperSpeed = _lastTension = 0f;
            _nextPrimary = _nextSecondary = _nextContact = time;
        }
        float lastSpeed = _heaveSpeed;
        _heaveSpeed = Mathf.Lerp(_heaveSpeed, (height - _height) / delta, 1f - Mathf.Exp(-9f * delta));
        float windGain = WindGain(wind, listener - _body.GlobalPosition);
        switch (_kind)
        {
            case VoyageBuoyKind.BellLight: SwingClapper(tilt, delta, time, windGain); break;
            case VoyageBuoyKind.WhistleSpar: AirPressure(lastSpeed, deadCalm, time, windGain); break;
            case VoyageBuoyKind.MooringDrum: DrumSounds(lastSpeed, boat, tension, time); break;
        }
        _height = height;
        _tilt = tilt;
        _lastTension = tension;
    }

    private void SwingClapper(float tilt, float delta, float time, float windGain)
    {
        float goal = -3.1f * tilt - 0.61f * (tilt - _tilt) / delta;
        _clapperSpeed += (16f * (goal - _clapperAngle) - 4.8f * _clapperSpeed) * delta;
        float angle = _clapperAngle + _clapperSpeed * delta;
        if (Mathf.Abs(angle) >= MaxClapperAngle)
        {
            float strike = Mathf.Clamp(Mathf.Abs(_clapperSpeed) / 3.1f, 0.14f, 1f);
            if (time >= _nextPrimary)
            {
                Play(_primary, strike, -4f + windGain);
                _nextPrimary = time + Mathf.Lerp(5.2f, 0.47f, strike);
            }
            angle = Mathf.Clamp(angle, -MaxClapperAngle, MaxClapperAngle);
            _clapperSpeed *= -0.31f;
        }
        _clapperAngle = angle;
        _visuals.PresentClapper(angle);
    }

    private void AirPressure(float lastSpeed, bool deadCalm, float time, float windGain)
    {
        if (deadCalm)
        {
            if (_primary.Playing) _primary.Stop();
            if (_secondary.Playing) _secondary.Stop();
            return;
        }
        const float CompressionSpeed = 0.19f, IntakeSpeed = -0.17f;
        if (lastSpeed < CompressionSpeed && _heaveSpeed >= CompressionSpeed && time >= _nextPrimary)
        {
            Play(_primary, Mathf.Clamp(_heaveSpeed * 0.92f, 0.32f, 1f), windGain + 1f);
            _nextPrimary = time + 1.35f;
        }
        if (lastSpeed > IntakeSpeed && _heaveSpeed <= IntakeSpeed && time >= _nextSecondary)
        {
            Play(_secondary, Mathf.Clamp(-_heaveSpeed, 0.34f, 1f), windGain - 8f);
            _nextSecondary = time + 0.6f;
        }
    }

    private void DrumSounds(float lastSpeed, SurveyBoat boat, float tension, float time)
    {
        if (lastSpeed > -0.56f && _heaveSpeed <= -0.56f && time >= _nextPrimary)
        {
            Play(_primary, Mathf.Clamp(-_heaveSpeed * 0.57f, 0.2f, 1f), -6f);
            _nextPrimary = time + 0.6f;
        }
        if (tension > 0.29f && (tension - _lastTension > 0.025f || _lastTension <= 0.29f) && time >= _nextSecondary)
        {
            Play(_secondary, tension, -6f);
            _nextSecondary = time + 1.18f;
        }
        if (time >= _nextContact && AtFender(boat))
        {
            Play(_contact, Mathf.Clamp(boat.VelocityXZ.Length() + Mathf.Abs(_heaveSpeed), 0.3f, 1f), -15f);
            _nextContact = time + 1.1f;
        }
    }

    private bool AtFender(SurveyBoat boat)
    {
        if (boat.VelocityXZ.LengthSquared() + _heaveSpeed * _heaveSpeed < 0.066f) return false;
        var local = boat.ToLocal(_body.GlobalPosition);
        float width = Mathf.Lerp(1.55f, 0.51f, Mathf.SmoothStep(2.0f, 3.8f, -local.Z));
        var gap = new Vector2(Mathf.Max(Mathf.Abs(local.X) - width, 0f), Mathf.Max(Mathf.Abs(local.Z) - 3.78f, 0f));
        return Mathf.Abs(local.Y) < 1.8f && gap.LengthSquared() <= 1.72f * 1.72f;
    }

    private AudioStreamPlayer3D Voice(string name, AudioStream sample, float range, float unit, StringName bus, int polyphony = 1)
    {
        var voice = new AudioStreamPlayer3D
        {
            Name = name, Stream = sample, MaxDistance = range, UnitSize = unit, Bus = bus, MaxPolyphony = polyphony
        };
        _body.AddChild(voice);
        return voice;
    }

    private static float WindGain(Vector2 wind, Vector3 sourceToListener)
    {
        var direction = new Vector2(sourceToListener.X, sourceToListener.Z).Normalized();
        return Mathf.Clamp(wind.Dot(direction) * 0.29f, -7f, 5f);
    }

    private static void Play(AudioStreamPlayer3D voice, float strength, float gain)
    {
        voice.PitchScale = Mathf.Lerp(0.93f, 1.06f, strength);
        voice.VolumeDb = Mathf.Lerp(-19f, 0f, strength) + gain;
        voice.Play();
    }
}
