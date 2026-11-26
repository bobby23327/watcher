using Godot;
using System;

// A rising crest must spill above the lip. A new bore needs a trough below it first.
internal sealed class OvertoppingBore
{
    internal const float DeckLength = 6.0f, DeckWidth = 3.06f;
    internal const float LipZ = 5.55f, LipY = -0.06f;
    private const float EntryDepth = 0.09f, ResetDepth = -0.12f;
    private const float Gravity = 9.81f, MaxDepth = 1.1f;
    private bool _armed, _seen;
    private float _lastClock, _lastLevel, _started, _speed;

    internal bool Active { get; private set; }
    internal float Travel { get; private set; }
    internal float Depth { get; private set; }
    internal float Length { get; private set; }

    internal void Clear()
    {
        _seen = _armed = Active = false;
        Travel = Depth = Length = 0;
    }

    internal void Observe(float clock, float surfaceOverLip)
    {
        if (!float.IsFinite(clock) || !float.IsFinite(surfaceOverLip))
            throw new ArgumentOutOfRangeException(nameof(surfaceOverLip));
        if (!_seen || clock < _lastClock || clock - _lastClock > 0.8f)
        {
            Clear();
            _seen = true;
            _lastClock = clock;
            _lastLevel = surfaceOverLip;
            _armed = surfaceOverLip < EntryDepth;
            return;
        }
        float dt = clock - _lastClock;
        if (dt <= 0) return;
        float rise = Mathf.Max(0, (surfaceOverLip - _lastLevel) / dt);
        _lastClock = clock;
        _lastLevel = surfaceOverLip;
        if (surfaceOverLip < ResetDepth) _armed = true;
        if (!Active && _armed && surfaceOverLip > EntryDepth && rise > 0)
            Start(clock, surfaceOverLip, rise);
    }

    internal void Advance(float clock)
    {
        if (!Active) return;
        Travel = (clock - _started) * _speed;
        if (Travel > DeckLength + Length) Active = false;
    }

    private void Start(float clock, float depth, float rise)
    {
        _armed = false;
        Active = true;
        _started = clock;
        Depth = Mathf.Clamp(depth + rise * rise / (2 * Gravity), EntryDepth, MaxDepth);
        _speed = Mathf.Sqrt(Gravity * Depth) + 1.4f;
        Length = 1.5f + 1.6f * Depth;
    }

    internal float LoadAt(Vector3 foot)
    {
        if (!Active) return 0;
        float along = LipZ - foot.Z;
        if (along < 0 || along > DeckLength || Mathf.Abs(foot.X) >= DeckWidth * 0.5f) return 0;
        float behind = Travel - along;
        float head = Mathf.SmoothStep(0, 0.25f, behind) * (1 - Mathf.SmoothStep(0.25f, Length, behind));
        float edge = 1 - Mathf.SmoothStep(0.38f, 0.5f, Mathf.Abs(foot.X) / DeckWidth);
        float bed = LipY + along * 0.016f;
        if (foot.Y < bed - 0.25f || foot.Y > bed + Depth * head + 0.18f) return 0;
        return Mathf.Clamp((0.20f + Depth) * head * edge, 0, 1);
    }
}
