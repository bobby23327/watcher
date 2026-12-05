using Godot;
using System;
using System.Buffers.Binary;
using Watcher.Domain.Acoustics;

internal sealed class TowerWakeAudio : IDisposable
{
    private const int SampleRate = 24000;
    private readonly Node3D _owner;
    private readonly ImmersionAudio _audio;
    private readonly AudioStreamPlayer3D _dieselCrank;
    private readonly AudioStreamPlayer3D _breakerClunk;
    private readonly AudioStreamPlayer3D _beaconIgnition;
    private readonly AudioStreamPlayer3D _clutchEngage;
    private bool _disposed;

    internal TowerWakeAudio(Node3D owner, ImmersionAudio audio)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        _dieselCrank = CreatePlayer("WakeDieselIgnition", BuildDieselIgnition(), unitSize: 6.5f, maxDistance: 72f, volumeDb: -2.0f);
        _breakerClunk = CreatePlayer("WakeBreakerClunk", BuildBreakerClunk(), unitSize: 7.0f, maxDistance: 85f, volumeDb: -6.0f);
        _beaconIgnition = CreatePlayer("WakeBeaconArc", BuildBeaconArcIgnition(), unitSize: 24.0f, maxDistance: 220f, volumeDb: -1.5f);
        _clutchEngage = CreatePlayer("WakeClutchEngage", BuildClutchEngage(), unitSize: 2.2f, maxDistance: 24f, volumeDb: -2.5f);
    }

    internal void PlayClutchEngage(Vector3 worldPosition)
    {
        if (_disposed || !AcousticPlayback.Enabled) return;
        _clutchEngage.GlobalPosition = worldPosition;
        _clutchEngage.Bus = _audio.NearBus;
        _audio.Voices.Play(_clutchEngage, AcousticVoiceClass.Focus);
        _audio.CaptionKey("UI_CAPTION_EQUIPMENT_RESPONSE", worldPosition, AcousticCaptionPriority.Interaction);
    }

    internal void PlayDieselIgnition(Vector3 worldPosition)
    {
        if (_disposed || !AcousticPlayback.Enabled) return;
        _dieselCrank.GlobalPosition = worldPosition;
        _dieselCrank.Bus = _audio.WorldEffectsBus;
        _audio.Voices.Play(_dieselCrank, AcousticVoiceClass.Focus);
    }

    internal void PlayBreakerClunk(Vector3 worldPosition, float pitchScale = 1f)
    {
        if (_disposed || !AcousticPlayback.Enabled) return;
        _breakerClunk.GlobalPosition = worldPosition;
        _breakerClunk.PitchScale = pitchScale;
        _breakerClunk.Bus = _audio.WorldEffectsBus;
        _audio.Voices.Play(_breakerClunk, AcousticVoiceClass.World);
    }

    internal void PlayBeaconArcIgnition(Vector3 worldPosition)
    {
        if (_disposed || !AcousticPlayback.Enabled) return;
        _beaconIgnition.GlobalPosition = worldPosition;
        _beaconIgnition.Bus = _audio.WorldEffectsBus;
        _audio.Voices.Play(_beaconIgnition, AcousticVoiceClass.Focus);
    }

    internal void StopAll()
    {
        if (_disposed) return;
        _audio.Voices.Stop(_dieselCrank);
        _audio.Voices.Stop(_breakerClunk);
        _audio.Voices.Stop(_beaconIgnition);
        _audio.Voices.Stop(_clutchEngage);
    }

    private AudioStreamPlayer3D CreatePlayer(string name, AudioStreamWav stream, float unitSize, float maxDistance, float volumeDb)
    {
        var player = new AudioStreamPlayer3D
        {
            Name = name,
            Stream = stream,
            UnitSize = unitSize,
            MaxDistance = maxDistance,
            VolumeDb = volumeDb,
            Bus = _audio.WorldEffectsBus,
        };
        _owner.AddChild(player);
        return player;
    }

    private static AudioStreamWav BuildClutchEngage()
    {
        const float duration = 0.56f;
        return Synthesize(duration, 4109, (t, rng) =>
        {
            float thud = MathF.Sin(MathF.Tau * (96f - 52f * t) * t) * MathF.Exp(-14f * t) * 0.62f;
            float ring = MathF.Sin(MathF.Tau * 680f * t) * MathF.Exp(-24f * t) * 0.16f;
            float latchTime = t - 0.11f;
            float latch = latchTime > 0f
                ? (MathF.Sin(MathF.Tau * 1180f * latchTime) * 0.24f + MathF.Sin(MathF.Tau * 290f * latchTime) * 0.34f) * MathF.Exp(-34f * latchTime)
                : 0f;
            float grit = NextNoise(rng) * MathF.Exp(-28f * t) * 0.18f;
            return thud + ring + latch + grit;
        });
    }

    private static AudioStreamWav BuildDieselIgnition()
    {
        const float duration = 2.15f;
        double phase = 0d;
        return Synthesize(duration, 8821, (t, rng) =>
        {
            float rpmFreq = t < 0.68f ? 19f + 7f * (t / 0.68f) : 26f + 22f * SmoothStep(0.68f, 1.95f, t);
            phase += Math.Tau * rpmFreq / SampleRate;
            float crankEnv = SmoothStep(0f, 0.05f, t) * (1f - SmoothStep(0.62f, 0.85f, t));
            float starter = (0.35f * MathF.Sin((float)phase * 4.5f) + 0.18f * MathF.Sin((float)phase * 9f)) * crankEnv;
            float compression = (0.45f + 0.55f * MathF.Sin(MathF.Tau * 3.1f * t)) * crankEnv * 0.32f;

            float cough1 = CylinderFire(t - 0.66f, 0.78f, rng);
            float cough2 = CylinderFire(t - 1.02f, 0.92f, rng);
            float rumbleEnv = SmoothStep(0.95f, 1.40f, t) * (1f - SmoothStep(1.80f, duration, t));
            float rumble = (0.42f * MathF.Sin((float)phase) + 0.26f * MathF.Sin((float)phase * 2f)
                + 0.12f * NextNoise(rng)) * rumbleEnv;
            return starter + compression + cough1 + cough2 + rumble;
        });
    }

    private static AudioStreamWav BuildBreakerClunk()
    {
        const float duration = 0.32f;
        return Synthesize(duration, 3371, (t, rng) =>
        {
            float clack = MathF.Sin(MathF.Tau * 165f * t) * MathF.Exp(-26f * t) * 0.52f;
            float snap = (MathF.Sin(MathF.Tau * 920f * t) * 0.22f + NextNoise(rng) * 0.24f) * MathF.Exp(-42f * t);
            float hum = MathF.Sin(MathF.Tau * 50f * t) * SmoothStep(0.02f, 0.08f, t) * (1f - SmoothStep(0.14f, duration, t)) * 0.18f;
            return clack + snap + hum;
        });
    }

    private static AudioStreamWav BuildBeaconArcIgnition()
    {
        const float duration = 2.85f;
        double motorPhase = 0d;
        return Synthesize(duration, 6143, (t, rng) =>
        {
            float arcPop = MathF.Sin(MathF.Tau * (110f - 48f * MathF.Min(t, 0.35f)) * t) * MathF.Exp(-11f * t) * 0.55f;
            float crackle = NextNoise(rng) * MathF.Exp(-14f * t) * 0.30f;
            float motorFreq = 46f + 54f * SmoothStep(0.14f, 2.35f, t);
            motorPhase += Math.Tau * motorFreq / SampleRate;
            float motorEnv = SmoothStep(0.10f, 0.55f, t) * (1f - SmoothStep(2.25f, duration, t));
            float hum = (0.34f * MathF.Sin((float)motorPhase) + 0.19f * MathF.Sin((float)motorPhase * 2f)
                + 0.09f * MathF.Sin((float)motorPhase * 3f)) * motorEnv;
            float arcBuzz = MathF.Sin(MathF.Tau * 150f * t) * SmoothStep(0f, 0.08f, t) * MathF.Exp(-1.6f * t) * 0.14f;
            return arcPop + crackle + hum + arcBuzz;
        });
    }

    private static float CylinderFire(float localTime, float gain, Random rng)
    {
        if (localTime < 0f || localTime > 0.36f) return 0f;
        float thump = MathF.Sin(MathF.Tau * (72f - 30f * localTime) * localTime) * MathF.Exp(-11f * localTime);
        float puff = NextNoise(rng) * MathF.Exp(-18f * localTime) * 0.35f;
        return (thump + puff) * gain * 0.55f;
    }

    private static AudioStreamWav Synthesize(float durationSeconds, int seed, Func<float, Random, float> sampleAt)
    {
        int count = Math.Max(1, (int)(SampleRate * durationSeconds));
        var data = new byte[count * 2];
        var rng = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            float sample = Math.Clamp(sampleAt(i / (float)SampleRate, rng), -0.96f, 0.96f);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)(sample * 32000f));
        }
        return new AudioStreamWav
        {
            MixRate = SampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            Data = data,
        };
    }

    private static float NextNoise(Random rng) => (float)(rng.NextDouble() * 2d - 1d);

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public void Dispose()
    {
        if (_disposed) return;
        StopAll();
        _disposed = true;
        FreePlayer(_dieselCrank);
        FreePlayer(_breakerClunk);
        FreePlayer(_beaconIgnition);
        FreePlayer(_clutchEngage);
    }

    private static void FreePlayer(AudioStreamPlayer3D player)
    {
        if (GodotObject.IsInstanceValid(player)) player.QueueFree();
    }
}
