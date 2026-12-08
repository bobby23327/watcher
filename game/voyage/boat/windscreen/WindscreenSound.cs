using Godot;
using System;
using Watcher.Domain.Acoustics;

internal sealed class WindscreenSound
{
    private const float FrictionAttackSeconds = 0.06f;
    private const float FrictionReleaseSeconds = 0.16f;
    private const float DefrostAttackSeconds = 0.70f;
    private const float DefrostReleaseSeconds = 0.90f;
    private const float DefrostBaseDb = -24f;
    private const float SilentEnvelope = 0.002f;

    private readonly AudioStreamPlayer3D _friction;
    private readonly AudioStreamPlayer3D _relay;
    private readonly AudioStreamPlayer3D _defrost;
    private ImmersionAudio _audio;
    private StringName _bus;
    private float _frictionEnvelope;
    private float _defrostEnvelope;

    internal WindscreenSound(AudioStreamPlayer3D friction, AudioStreamPlayer3D relay, AudioStreamPlayer3D defrost = null)
    {
        _friction = friction ?? throw new ArgumentNullException(nameof(friction));
        _relay = relay ?? throw new ArgumentNullException(nameof(relay));
        _defrost = defrost;
        if (_friction.Stream == null || _relay.Stream == null)
            throw new InvalidOperationException("Boat windscreen requires authored wiper audio streams.");
    }

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        UpdateBuses();
    }

    internal void Present(bool nearby, float speed, float dryLoad, bool defrost, float delta)
    {
        if (_audio != null) UpdateBuses();
        if (!nearby)
        {
            Stop();
            return;
        }
        PresentWiper(speed, dryLoad, delta);
        PresentDefrost(defrost, delta);
    }

    internal void Reverse()
    {
        if (!AcousticPlayback.Enabled) return;
        if (_audio != null)
        {
            UpdateBuses();
            _audio.Voices.Play(_relay, AcousticVoiceClass.Focus);
            return;
        }
        _relay.Play();
    }

    internal void Stop()
    {
        _frictionEnvelope = 0f;
        _defrostEnvelope = 0f;
        StopVoice(_friction);
        StopVoice(_relay);
        if (_defrost != null) StopVoice(_defrost);
    }

    internal void Release()
    {
        Stop();
        if (_audio != null)
        {
            _audio.Voices.Detach(_friction);
            _audio.Voices.Detach(_relay);
            if (_defrost != null) _audio.Voices.Detach(_defrost);
        }
    }

    private void PresentWiper(float speed, float dryLoad, float delta)
    {
        float target = speed >= 0.01f ? Mathf.Clamp(speed, 0f, 1f) : 0f;
        _frictionEnvelope = Approach(_frictionEnvelope, target, delta, FrictionAttackSeconds, FrictionReleaseSeconds);
        if (_frictionEnvelope <= SilentEnvelope)
        {
            _frictionEnvelope = 0f;
            if (_friction.Playing) StopVoice(_friction);
            return;
        }
        _friction.VolumeDb = Mathf.Lerp(-36f, -24f, dryLoad) + Mathf.LinearToDb(_frictionEnvelope);
        _friction.PitchScale = Mathf.Lerp(0.84f, 1.14f, speed) * Mathf.Lerp(0.92f, 1.05f, dryLoad);
        PlayLoop(_friction);
    }

    private void PresentDefrost(bool enabled, float delta)
    {
        if (_defrost == null || _defrost.Stream == null) return;
        _defrostEnvelope = Approach(_defrostEnvelope, enabled ? 1f : 0f, delta, DefrostAttackSeconds, DefrostReleaseSeconds);
        if (_defrostEnvelope <= SilentEnvelope)
        {
            _defrostEnvelope = 0f;
            if (_defrost.Playing) StopVoice(_defrost);
            return;
        }
        _defrost.VolumeDb = DefrostBaseDb + Mathf.LinearToDb(_defrostEnvelope);
        PlayLoop(_defrost);
    }

    private void UpdateBuses()
    {
        var route = _audio.ListenerRoom == AcousticRoom.Wheelhouse ? _audio.NearBus : _audio.WorldEffectsBus;
        if (_bus == route) return;
        _bus = route;
        _friction.Bus = _relay.Bus = route;
        if (_defrost != null) _defrost.Bus = route;
    }

    private void PlayLoop(AudioStreamPlayer3D voice)
    {
        if (!AcousticPlayback.Enabled || voice.Playing) return;
        if (_audio == null) voice.Play();
        else _audio.Voices.Play(voice, AcousticVoiceClass.Focus, loop: true);
    }

    private void StopVoice(AudioStreamPlayer3D voice)
    {
        if (_audio != null) _audio.Voices.Stop(voice);
        else if (voice.Playing) voice.Stop();
    }

    private static float Approach(float current, float target, float delta, float attack, float release)
    {
        float duration = target >= current ? attack : release;
        return Mathf.MoveToward(current, target, Mathf.Max(0f, delta) / duration);
    }
}
