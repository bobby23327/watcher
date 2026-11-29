using Godot;
using System;
using System.Buffers.Binary;

internal sealed class WindscreenSweepHistory
{
    internal const int SectorCount = 64;
    internal const int ByteCount = SectorCount * sizeof(ushort);
    private const float WipedFraction = 0.96f;
    private readonly WiperSector _sector;
    private readonly float[] _clearance = new float[SectorCount];
    private readonly float[] _arrival = new float[SectorCount];
    private readonly Vector2[] _rays = new Vector2[SectorCount];
    private bool _cleared;
    private bool _dirty;

    internal WindscreenSweepHistory(WiperSector sector)
    {
        _sector = sector;
        for (int i = 0; i < SectorCount; i++)
        {
            float fraction = (i + 0.5f) / SectorCount;
            _arrival[i] = Mathf.Acos(1f - 2f * fraction) / Mathf.Pi;
            _rays[i] = Vector2.FromAngle(sector.AngleAt(fraction));
        }
    }

    internal float ClearanceAt(Vector2 point)
    {
        float fraction = _sector.SweepFraction(point);
        if (fraction < 0f) return 0f;
        return _clearance[Mathf.Min((int)(fraction * SectorCount), SectorCount - 1)];
    }

    internal void Advance(float refillPerSecond, float seconds, WiperSweep sweep)
    {
        if (!_cleared && !sweep.ScrapesWater) return;
        _cleared = false;
        for (int i = 0; i < SectorCount; i++)
        {
            float arrival = sweep.TowardRight ? 1f - _arrival[i] : _arrival[i];
            float refill = seconds;
            float exposed = _clearance[i];
            if (sweep.ScrapesWater && arrival >= sweep.From && arrival <= sweep.To)
            {
                exposed = WipedFraction;
                refill *= (sweep.To - arrival) / (sweep.To - sweep.From);
            }
            SetClearance(i, Mathf.Max(0f, exposed - refillPerSecond * refill));
            _cleared |= _clearance[i] > 0f;
        }
    }

    internal void Rewet(Vector2 center, float radius, float strength)
    {
        if (!_cleared) return;
        var offset = center - _sector.Pivot;
        for (int i = 0; i < SectorCount; i++)
        {
            var ray = _rays[i];
            float distanceAlong = Mathf.Clamp(offset.Dot(ray), _sector.InnerRadius, _sector.OuterRadius);
            float overlap = 1f - Mathf.SmoothStep(0f, radius, (offset - ray * distanceAlong).Length());
            SetClearance(i, _clearance[i] * (1f - overlap * strength));
        }
    }

    internal bool WriteChanged(Span<byte> bytes)
    {
        if (!_dirty) return false;
        bool changed = false;
        for (int i = 0; i < SectorCount; i++)
        {
            var current = bytes.Slice(i * sizeof(ushort), sizeof(ushort));
            ushort next = BitConverter.HalfToUInt16Bits((Half)_clearance[i]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(current) == next) continue;
            BinaryPrimitives.WriteUInt16LittleEndian(current, next);
            changed = true;
        }
        _dirty = false;
        return changed;
    }

    internal void Reset()
    {
        if (!_cleared) return;
        Array.Clear(_clearance);
        _cleared = false;
        _dirty = true;
    }

    private void SetClearance(int bin, float value)
    {
        _dirty |= _clearance[bin] != value;
        _clearance[bin] = value;
    }
}

internal readonly record struct WiperSweep(float From, float To, bool TowardRight)
{
    internal bool ScrapesWater => To > From;
}
