using Godot;
using System;
using System.Runtime.InteropServices;

internal enum SpecialWave { CleanupSet, RogueWave, Clapotis }

// One row per independent event. Phase advances on the wave clock without texture uploads.
internal sealed class SpecialSea : IDisposable
{
    internal static readonly string[] ShaderInputs = ["special_sea_state", "special_sea_parameters"];
    private const int Columns = 16, Rows = 3;
    private readonly Vector4[] _parameters = new Vector4[Rows * Columns];
    private readonly float[] _ends = new float[Rows];
    private Image _image;
    private ImageTexture _texture;
    private float _strengthRate;
    internal int Mask { get; private set; }
    internal float Clock { get; private set; }
    internal float Strength { get; private set; } = 1;
    internal Vector2 RogueHeading { get; private set; }
    internal Vector2 RogueTarget { get; private set; }

    private Span<Vector4> Row(SpecialWave wave) => _parameters.AsSpan((int)wave * Columns, Columns);
    internal ReadOnlySpan<Vector4> Parameters(SpecialWave wave) => Row(wave);
    internal bool Active(SpecialWave wave) => (Mask & (1 << (int)wave)) != 0;
    internal float Remaining(SpecialWave wave) => Active(wave) ? Mathf.Max(0, _ends[(int)wave] - Clock) : 0;

    internal void Start(SpecialWave wave, Vector2 target, Vector2 heading, float rms, float halfWall = 0)
    {
        if (!target.IsFinite() || !heading.IsNormalized() || !(float.IsFinite(rms) && rms > 0))
            throw new ArgumentException("A sea event needs a finite target, unit heading and positive swell RMS.");
        var row = Row(wave);
        row.Clear();
        switch (wave)
        {
            case SpecialWave.CleanupSet: _ends[0] = CleanupSet.Begin(row, target, heading, Clock, rms); break;
            case SpecialWave.RogueWave:
                _ends[1] = RogueWave.Begin(row, target, heading, Clock, rms);
                RogueTarget = target;
                RogueHeading = heading;
                break;
            case SpecialWave.Clapotis:
                Clapotis.Begin(row, target, heading, halfWall, Clock, rms);
                _ends[2] = float.PositiveInfinity;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(wave));
        }
        Mask |= 1 << (int)wave;
        Publish();
    }

    internal void SetBarrier(RogueBarrier barrier)
    {
        if (barrier.WriteTo(Row(SpecialWave.RogueWave))) Publish();
    }

    internal void Stop(SpecialWave wave) => Mask &= ~(1 << (int)wave);
    internal void Clear() => Mask = 0;

    internal void Advance(float clock, float calm)
    {
        if (clock < Clock || calm >= 1) Clear();
        float elapsed = clock - Clock;
        if (elapsed > 0) _strengthRate = (1 - calm - Strength) / elapsed;
        Clock = clock;
        Strength = 1 - calm;
        if (Mask == 0) return;
        for (int i = 0; i < Rows; i++)
            if (clock >= _ends[i]) Stop((SpecialWave)i);
    }

    internal SeaWaveMotion Sample(Vector2 p, bool withVelocity = true)
    {
        var total = SeaWaveMotion.Identity;
        if (Active(SpecialWave.CleanupSet)) total = CleanupSet.Sample(Row(SpecialWave.CleanupSet), p, Clock, withVelocity);
        if (Active(SpecialWave.RogueWave))
        {
            var row = Row(SpecialWave.RogueWave);
            total = Combine(total, RogueBarrier.Transmit(row, p, RogueWave.Sample(row, p, Clock, withVelocity)));
        }
        if (Active(SpecialWave.Clapotis)) total = Combine(total, Clapotis.Sample(Row(SpecialWave.Clapotis), p, Clock));
        return new(Mathf.Lerp(1, total.Gain, Strength), total.GainRate * Strength + (total.Gain - 1) * _strengthRate,
            total.Offset * Strength, total.Velocity * Strength + total.Offset * _strengthRate);
    }

    internal bool AffectsSurface(Vector2 point)
    {
        if (Mask == 0) return false;
        var wave = Sample(point);
        return Mathf.Abs(wave.Gain - 1) > 0.05f || wave.Offset.LengthSquared() > 0.01f;
    }

    private static SeaWaveMotion Combine(SeaWaveMotion a, SeaWaveMotion b) =>
        new(a.Gain * b.Gain, a.GainRate * b.Gain + a.Gain * b.GainRate, a.Offset + b.Offset, a.Velocity + b.Velocity);

    private void Publish()
    {
        byte[] bytes = MemoryMarshal.AsBytes(_parameters.AsSpan()).ToArray();
        if (_image == null)
        {
            _image = Image.CreateFromData(Columns, Rows, false, Image.Format.Rgbaf, bytes);
            _texture = ImageTexture.CreateFromImage(_image);
        }
        else
        {
            _image.SetData(Columns, Rows, false, Image.Format.Rgbaf, bytes);
            _texture.Update(_image);
        }
    }

    internal void BindTo(ShaderMaterial material)
    {
        material.SetShaderParameter("special_sea_state", Mask == 0 ? Vector3.Zero : new Vector3(Mask, Strength, Clock));
        if (_texture != null && material.GetShaderParameter("special_sea_parameters").AsGodotObject() != _texture)
            material.SetShaderParameter("special_sea_parameters", _texture);
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _image?.Dispose();
    }
}
