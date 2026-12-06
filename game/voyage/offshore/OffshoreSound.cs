using Godot;
using System;
using Watcher.Domain.Acoustics;

internal enum OffshoreCue { Blow, Whale, Container, Canister, Repair, Seal }

internal sealed class OffshoreSound
{
    private const string AssetPath = "res://game/voyage/offshore/audio/";
    private readonly ImmersionAudio _audio;
    private readonly AudioStreamPlayer3D[] _emitters;

    internal OffshoreSound(Node3D parent, ImmersionAudio audio)
    {
        _audio = audio;
        _emitters =
        [
            Create(parent, "whale_blow.wav", 840f, -9f, audio.WorldEffectsBus),
            Create(parent, "whale_call.wav", 1450f, -3f, audio.WaterEffectsBus),
            Create(parent, "container_hit.wav", 75f, -6f, audio.WorldEffectsBus),
            Create(parent, "canister_ring.wav", 35f, -12f, audio.WorldEffectsBus),
            Create(parent, "timber_tap.wav", 18f, -10f, audio.NearBus),
            Create(parent, "seal_splash.wav", 110f, -13f, audio.WorldEffectsBus),
        ];
    }

    private static AudioStreamPlayer3D Create(Node3D owner, string asset, float range, float gain, StringName bus)
    {
        var player = new AudioStreamPlayer3D
        {
            Stream = GD.Load<AudioStream>(AssetPath + asset) ?? throw new InvalidOperationException($"Missing offshore audio cue '{asset}'."),
            MaxDistance = range,
            VolumeDb = gain,
            UnitSize = range * 0.58f,
            Bus = bus,
        };
        owner.AddChild(player);
        return player;
    }

    internal void Play(OffshoreCue cue, Vector3 at)
    {
        AudioStreamPlayer3D player = _emitters[(int)cue];
        if (player.Playing) return;
        player.GlobalPosition = at;
        var group = cue is OffshoreCue.Whale or OffshoreCue.Repair ? AcousticVoiceClass.Focus : AcousticVoiceClass.World;
        if (!_audio.Voices.Play(player, group)) return;
        if (cue == OffshoreCue.Whale)
            _audio.CaptionKey("UI_CAPTION_HYDROPHONE_WHALE", at, AcousticCaptionPriority.Interaction);
        else if (cue == OffshoreCue.Blow) _audio.CaptionKey("UI_CAPTION_WHALE_BLOW", at);
    }

    internal void Stop(OffshoreCue cue) => _audio.Voices.Stop(_emitters[(int)cue]);

    internal void Reset()
    {
        foreach (var emitter in _emitters) _audio.Voices.Stop(emitter);
    }

    internal void Rebase(Vector3 shift)
    {
        foreach (var emitter in _emitters)
            if (emitter.Playing) emitter.GlobalPosition += shift;
    }
}
