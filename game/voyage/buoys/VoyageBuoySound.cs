using Godot;
using System;
using Watcher.Domain.Acoustics;

internal sealed class VoyageBuoySamples(AcousticBank bank)
{
    internal AcousticCue Bell { get; } = bank.Require("buoy.route.bell");
    internal AcousticCue Horn { get; } = bank.Require("buoy.route.horn");
    internal AcousticCue Intake { get; } = bank.Require("buoy.route.intake");
    internal AcousticCue Drum { get; } = bank.Require("buoy.route.drum");
    internal AcousticCue Chain { get; } = bank.Require("buoy.route.chain");
    internal AcousticCue Rubber { get; } = bank.Require("buoy.route.fender");
}

internal sealed class VoyageBuoySound
{
    private sealed record BuoyVoice(AudioStreamPlayer3D Player, AcousticCue Cue);

    private const float MaxClapperAngle = 0.39f;
    private readonly Node3D _body;
    private readonly VoyageBuoyKind _kind;
    private readonly VoyageBuoyVisuals _visuals;
    private readonly ImmersionAudio _audio;
    private readonly bool _playbackEnabled = AcousticPlayback.Enabled;
    private readonly BuoyVoice _primary, _secondary, _contact;
    private bool _sampled;
    private float _height, _heaveSpeed, _tilt, _clapperAngle, _clapperSpeed;
    private float _nextPrimary, _nextSecondary, _nextContact;

    internal VoyageBuoySound(Node3D body, VoyageBuoyKind kind, VoyageBuoySamples bank,
        VoyageBuoyVisuals visuals, ImmersionAudio audio)
    {
        _body = body;
        _kind = kind;
        _visuals = visuals;
        _audio = audio;
        int variant = Math.Abs(Mathf.RoundToInt(body.Position.X * 0.1f + body.Position.Z * 0.1f));
        (_primary, _secondary, _contact) = kind switch
        {
            VoyageBuoyKind.BellLight => (CreateVoice("BellVoice", bank.Bell, 32f, variant), (BuoyVoice)null, (BuoyVoice)null),
            VoyageBuoyKind.WhistleSpar => (CreateVoice("HornVoice", bank.Horn, 42f, variant),
                CreateVoice("IntakeVoice", bank.Intake, 5f, variant), null),
            VoyageBuoyKind.MooringDrum => (CreateVoice("DrumVoice", bank.Drum, 8f, variant),
                CreateVoice("ChainVoice", bank.Chain, 6f, variant), CreateVoice("FenderVoice", bank.Rubber, 3f, variant)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal float RangeMeters => _primary.Cue.RangeMeters;
    internal void Stop()
    {
        if (!_sampled) return;
        _sampled = false;
        _audio.Voices.Stop(_primary.Player);
        if (_secondary != null) _audio.Voices.Stop(_secondary.Player);
        if (_contact != null) _audio.Voices.Stop(_contact.Player);
    }

    internal void Advance(float delta, bool deadCalm, Vector2 wind, Vector3 listener, SurveyBoat boat, float time)
    {
        float height = _body.GlobalPosition.Y;
        float tilt = _body.GlobalBasis.X.Normalized().Y;
        if (!_sampled)
        {
            _sampled = true;
            _height = height;
            _tilt = tilt;
            _heaveSpeed = 0f;
            _clapperAngle = _clapperSpeed = 0f;
            _nextPrimary = _nextSecondary = _nextContact = time;
        }
        float lastSpeed = _heaveSpeed;
        _heaveSpeed = Mathf.Lerp(_heaveSpeed, (height - _height) / delta, 1f - Mathf.Exp(-9f * delta));
        float windGain = WindGain(wind, listener - _body.GlobalPosition);
        switch (_kind)
        {
            case VoyageBuoyKind.BellLight: SwingClapper(tilt, delta, time, windGain); break;
            case VoyageBuoyKind.WhistleSpar: AirPressure(lastSpeed, deadCalm, time, windGain); break;
            case VoyageBuoyKind.MooringDrum: DrumSounds(lastSpeed, boat, time); break;
        }
        _height = height;
        _tilt = tilt;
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
        // Let any sounding one-shot decay naturally instead of chopping mid-blast when entering dead calm.
        if (deadCalm) return;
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

    private void DrumSounds(float lastSpeed, SurveyBoat boat, float time)
    {
        if (lastSpeed > -0.56f && _heaveSpeed <= -0.56f && time >= _nextPrimary)
        {
            Play(_primary, Mathf.Clamp(-_heaveSpeed * 0.57f, 0.2f, 1f), -6f);
            _nextPrimary = time + 0.6f;
        }
        if (_secondary != null && lastSpeed < 0.48f && _heaveSpeed >= 0.48f && time >= _nextSecondary)
        {
            Play(_secondary, Mathf.Clamp((_heaveSpeed - 0.35f) * 0.9f, 0.22f, 0.85f), -12f);
            _nextSecondary = time + 2.6f;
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
        const float FenderReach = 1.72f * VoyageBuoyPlacement.ModelScale;
        return Mathf.Abs(local.Y) < 1.8f && gap.LengthSquared() <= FenderReach * FenderReach;
    }

    private BuoyVoice CreateVoice(string name, AcousticCue cue, float unit, int variant)
    {
        var player = new AudioStreamPlayer3D
        {
            Name = name, Stream = cue.Select(variant), MaxDistance = cue.RangeMeters, UnitSize = unit,
            Bus = _audio.WorldEffectsBus, MaxPolyphony = 1
        };
        _body.AddChild(player);
        return new(player, cue);
    }

    private static float WindGain(Vector2 wind, Vector3 sourceToListener)
    {
        var direction = new Vector2(sourceToListener.X, sourceToListener.Z).Normalized();
        return Mathf.Clamp(wind.Dot(direction) * 0.29f, -7f, 5f);
    }

    private void Play(BuoyVoice voice, float strength, float gain)
    {
        if (!_playbackEnabled) return;
        voice.Player.PitchScale = Mathf.Lerp(0.93f, 1.06f, strength);
        voice.Player.VolumeDb = voice.Cue.Level(strength) + gain;
        _audio.Voices.Play(voice.Player, AcousticVoiceClass.World);
    }
}
