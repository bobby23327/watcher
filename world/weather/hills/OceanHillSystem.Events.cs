using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class OceanHillSystem
{
    internal int ActiveEventCount(double waveSeconds)
    {
        CheckClock(waveSeconds);
        int count = 0;
        foreach (var entry in _events)
            if (entry.Active(waveSeconds)) count++;
        return count;
    }

    internal OceanHillEvent[] CaptureEvents(double waveSeconds)
    {
        int count = ActiveEventCount(waveSeconds);
        if (count == 0) return Array.Empty<OceanHillEvent>();
        var result = new OceanHillEvent[count];
        int index = 0;
        foreach (var entry in _events)
            if (entry.Active(waveSeconds)) result[index++] = entry;
        return result;
    }

    internal int InjectTemporary(Vector2 chartCenter, OceanHillArchetype archetype, double waveSeconds, float lifetimeSeconds)
    {
        CheckClock(waveSeconds);
        var active = CaptureEvents(waveSeconds);
        if (active.Length == MaximumLocalEvents) throw new InvalidOperationException("All four local sea events are active.");
        Span<bool> occupied = stackalloc bool[MaximumLocalEvents];
        occupied.Clear();
        foreach (var e in active) occupied[e.Slot] = true;
        int slot = occupied.IndexOf(false);
        int id = EventId(chartCenter, archetype, (float)waveSeconds, active);
        var entry = new OceanHillEvent(id, chartCenter, archetype, waveSeconds, lifetimeSeconds, slot, DriftAt(waveSeconds));
        entry.Validate();
        _events.RemoveAll(e => e.StartSeconds + e.LifetimeSeconds <= waveSeconds || e.StartSeconds >= waveSeconds && e.Slot == slot);
        _events.Add(entry);
        Republish(waveSeconds);
        return id;
    }

    internal void RestoreEvents(ReadOnlySpan<OceanHillEvent> events, double waveSeconds)
    {
        CheckClock(waveSeconds);
        ValidateEvents(events, waveSeconds);
        _events.Clear();
        foreach (var e in events) _events.Add(e);
        Republish(waveSeconds);
    }

    internal static void ValidateEvents(ReadOnlySpan<OceanHillEvent> events, double seconds)
    {
        if (events.Length > MaximumLocalEvents) throw new ArgumentOutOfRangeException(nameof(events));
        var ids = new HashSet<int>();
        int slots = 0;
        foreach (var e in events)
        {
            e.Validate();
            if (!e.Active(seconds) || !ids.Add(e.Id) || (slots & 1 << e.Slot) != 0)
                throw new ArgumentException("Saved local water hills require unique active events and slots.", nameof(events));
            slots |= 1 << e.Slot;
        }
    }

    private static int EventId(Vector2 center, OceanHillArchetype type, float seconds, OceanHillEvent[] active)
    {
        uint hash = 2166136261u;
        foreach (uint part in (ReadOnlySpan<uint>)[BitConverter.SingleToUInt32Bits(center.X),
            BitConverter.SingleToUInt32Bits(center.Y), BitConverter.SingleToUInt32Bits(seconds), (uint)type])
            hash = unchecked((hash ^ part) * 16777619u);
        int id = (int)(hash % int.MaxValue) + 1;
        while (Array.Exists(active, entry => entry.Id == id)) id = id == int.MaxValue ? 1 : id + 1;
        return id;
    }

    private OceanHillEntity[] LocalEntities(double seconds, Vector4 field)
    {
        var result = Array.Empty<OceanHillEntity>();
        foreach (var e in _events)
        {
            if (!e.Active(seconds)) continue;
            if (result.Length == 0) result = new OceanHillEntity[MaximumLocalEvents];
            var random = new Random(e.Id);
            var shape = ConfigureShape(_config, DrawShape(e.Archetype, random));
            var direction = Vector2.FromAngle(Between(random, -Mathf.Pi, Mathf.Pi));
            var velocity = direction * Between(random, 1.35f, 2.7f);
            var birthField = OceanHillSnapshot.WarpParameters(field.X, e.StartSeconds);
            var center = OceanHillSnapshot.Warp(e.Center, birthField, out _) + velocity * (float)(DriftAt(seconds) - e.BirthDrift);
            var birth = new Birth(e.Archetype, e.Center, velocity, direction.Orthogonal(), shape, 0, 1f);
            float age = (float)((seconds - e.StartSeconds) / e.LifetimeSeconds);
            float envelope = SmoothLife(4f * age) * SmoothLife(4f * (1f - age));
            result[e.Slot] = Pack(birth, center, envelope, _driftSpeed);
        }
        return result;
    }

    private static float SmoothLife(float t)
    {
        t = Mathf.Clamp(t, 0, 1);
        return t * t * t * (10f + t * (-15f + 6f * t));
    }
}
