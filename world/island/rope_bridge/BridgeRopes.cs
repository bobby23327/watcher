using Godot;
using System;
using Watcher.Domain.Bridges;
using System.Collections.Generic;

[Tool]
public partial class BridgeRopes : Node3D
{
    public const float HandRope = 0.038f;
    public const float FootRope = 0.043f;
    public const float HandHeight = 1.18f;
    public const float HandrailOutset = 0.17f;
    public const float MidspanHandropeSag = 0.036f;
    public const float CarrierDepth = 0.13f;
    public const float CarrierBottom = -CarrierDepth - FootRope;
    private const float HandropeTravel = 0.14f;
    private const float HandropeFrequencyHz = 1.7f;
    private const float HandropeDamping = 3.8f;
    private const float GaleTravel = 0.077f;
    private const float MaxHandSag = 0.105f;
    private const int FirstFreeEndRow = 3;

    private readonly record struct RiggingBay(Vector3 FootA, Vector3 HandA, Vector3 FootB, Vector3 HandB);
    private readonly record struct Guard(SpanContact A, SpanContact B);
    private sealed class HandSpan
    {
        internal FlexibleSpan Flex;
        internal Guard Rail;
        internal Guard? Lower;
        internal Guard? Diagonal;
        internal Vector3 Midpoint;
        internal Vector3 Velocity;
        internal Vector3 Inertia;
    }

    private HandSpan[,] _hands;
    private BridgeDeckBay[] _deck;
    private sealed class TornHandrail
    {
        internal readonly BridgeFreeEnd LongEnd = new(0.52f, 0.019f);
        internal readonly BridgeFreeEnd ShortEnd = new(0.38f, 0.026f);
    }

    private TornHandrail[] _torn;
    private BridgeCondition _condition;
    private float[] _handLengths;
    private Vector3 _origin;
    private Vector3 _run;
    private Vector3 _across;
    private Vector3 _along;
    private float _width;
    private DeformationTexture _state;
    private BridgeRigVisuals _visuals;
    private Vector3 _airflow;
    private float _phase;
    internal ImageTexture StateTexture => _state.Texture;

    internal void Prepare(BridgeDeckBay[] deck, Vector3[] rest, Vector3 across, float width, BridgeCondition condition)
    {
        _deck = deck;
        _width = width;
        _across = across;
        _origin = rest[0];
        _run = rest[^1] - _origin;
        _along = _run.Slide(Vector3.Up).Normalized();
        _condition = condition;
        _hands = new HandSpan[deck.Length, 2];
        _handLengths = new float[deck.Length];
        _torn = new TornHandrail[condition.Breaks.Count];
        for (int i = 0; i < _torn.Length; i++) _torn[i] = new TornHandrail();
        _state = new DeformationTexture(Mathf.Max(rest.Length, BridgeFreeEnd.Nodes), FirstFreeEndRow + 2 * _torn.Length);
        _visuals = new BridgeRigVisuals(this, _state, rest, across, width);
    }

    internal IEnumerable<Action> BuildVisuals(ArrayMesh hitch, List<BridgeRigVisuals.ShoreCord> shoreCords) =>
        _visuals.Build(_condition, hitch, shoreCords);

    internal void BuildGuards(int bay, Vector3[] rest)
    {
        float chord = rest[bay].DistanceTo(rest[bay + 1]);
        _handLengths[bay] = chord + (8f / 3f) * MidspanHandropeSag * MidspanHandropeSag / chord;
        for (int side = 0; side < 2; side++)
        {
            if (_condition.TryGetBreak(new(bay, (HandrailSide)side), out _)) continue;
            var flex = new FlexibleSpan(this, HandropeTravel, HandropeFrequencyHz, HandropeDamping);
            _hands[bay, side] = new HandSpan
            {
                Flex = flex, Rail = MakeGuard(_deck[bay], flex, HandRope),
                Lower = bay % 3 != 1 ? MakeGuard(_deck[bay], flex, 0.014f) : null,
                Diagonal = bay % 2 == side ? MakeGuard(_deck[bay], flex, 0.012f) : null
            };
        }
    }

    private static Guard MakeGuard(Node3D deck, FlexibleSpan flex, float radius)
    {
        var a = SpanContact.CreateDrivenCapsule(flex, radius);
        var b = SpanContact.CreateDrivenCapsule(flex, radius);
        deck.AddChild(a);
        deck.AddChild(b);
        return new Guard(a, b);
    }

    internal void Refit(Vector3[] centers, Vector3[] banks, float[] rolls, float delta, float windDelta,
        HorizontalWind wind, BridgeAerodynamics air)
    {
        for (int bay = 0; bay < _deck.Length; bay++)
            RefitBay(bay, centers, banks, delta, windDelta, wind, air);
        CapturePose(centers, rolls, air);
    }

    internal void RefitBay(int bay, Vector3[] centers, Vector3[] banks, float delta, float windDelta,
        HorizontalWind wind, BridgeAerodynamics air)
    {
        var toBay = _deck[bay].Transform.AffineInverse();
        for (int side = 0; side < 2; side++)
        {
            var pins = Ends(centers, banks, bay, side * 2 - 1);
            if (_condition.TryGetBreak(new(bay, (HandrailSide)side), out int index)) RefitTails(index, pins, wind, air, delta);
            else RefitHand(_hands[bay, side], pins, bay, side, toBay, wind, delta, windDelta, air.Time);
        }
    }

    internal void CapturePose(Vector3[] centers, float[] rolls, BridgeAerodynamics air)
    {
        WriteDeck(centers, rolls);
        _airflow = air.Airflow;
        _phase = air.Phase;
    }

    internal void Present()
    {
        _visuals.Wind(_airflow, _phase);
        _state.Upload();
    }

    private void WriteDeck(Vector3[] centers, float[] rolls)
    {
        for (int i = 0; i < centers.Length; i++)
        {
            var change = centers[i] - (_origin + _run * ((float)i / _deck.Length));
            _state.Write(i, 0, new Vector3(change.Dot(_across), change.Y, rolls[i]));
        }
    }

    private RiggingBay Ends(Vector3[] centers, Vector3[] banks, int i, int side)
    {
        float carrier = side * _width * BridgeJoinery.DeckRopeOffset;
        float rail = side * (_width * 0.5f + HandrailOutset);
        var upA = _along.Cross(banks[i]);
        var upB = _along.Cross(banks[i + 1]);
        return new RiggingBay(centers[i] + banks[i] * carrier - upA * CarrierDepth,
            centers[i] + banks[i] * rail + upA * HandHeight,
            centers[i + 1] + banks[i + 1] * carrier - upB * CarrierDepth,
            centers[i + 1] + banks[i + 1] * rail + upB * HandHeight);
    }

    private void RefitTails(int index, RiggingBay pins, HorizontalWind wind, BridgeAerodynamics air, float delta)
    {
        var along = pins.HandA.DirectionTo(pins.HandB);
        var tails = _torn[index];
        int row = FirstFreeEndRow + 2 * index;
        tails.LongEnd.Advance(pins.HandA, along, TailWind(pins.HandA, wind, air, 0f), delta);
        tails.ShortEnd.Advance(pins.HandB, -along, TailWind(pins.HandB, wind, air, Mathf.Pi * 0.5f), delta);
        tails.LongEnd.Write(_state, row, _visuals.Origin);
        tails.ShortEnd.Write(_state, row + 1, _visuals.Origin);
    }

    private Vector3 TailWind(Vector3 anchor, HorizontalWind wind, BridgeAerodynamics air, float phaseOffset)
    {
        const float steadyWind = 0.85f;
        const float gustGain = 0.48f;
        const float wakeGain = 0.12f;
        float gust = wind.GustAt(ToGlobal(anchor), air.Time);
        float wake = Mathf.Sin(air.Phase * 0.76f + phaseOffset);
        return air.Airflow * (steadyWind + gustGain * gust) + _across * (wake * wakeGain * air.Airflow.Length());
    }

    private void RefitHand(HandSpan hand, RiggingBay pins, int bay, int side, Transform3D toBay,
        HorizontalWind wind, float delta, float windDelta, float windTime)
    {
        hand.Flex.SetAnchors(pins.HandA, pins.HandB);
        var midpoint = (pins.HandA + pins.HandB) * 0.5f;
        var drift = wind.GustDisplacement(ToGlobal(midpoint), windTime, GaleTravel);
        hand.Flex.Advance(delta, windDelta, drift);
        var bow = hand.Flex.Deflection(0.5f) + InertialDrift(hand, midpoint, delta);
        float chord = pins.HandA.DistanceTo(pins.HandB);
        float sag = Mathf.Min(MaxHandSag, Mathf.Sqrt(0.375f * chord * Mathf.Max(0f, _handLengths[bay] - chord)));
        _state.Write(bay, side + 1, bow, sag);
        Fit(hand.Rail, pins.HandA, pins.HandB, bow - Vector3.Up * sag, toBay);
        if (hand.Lower is { } lower)
            Fit(lower, pins.FootA.Lerp(pins.HandA, 0.46f), pins.FootB.Lerp(pins.HandB, 0.46f), bow, toBay);
        if (hand.Diagonal is { } diagonal)
            Fit(diagonal, pins.FootA.Lerp(pins.HandA, 0.045f), pins.FootB.Lerp(pins.HandB, 0.81f), bow, toBay);
    }

    private static Vector3 InertialDrift(HandSpan hand, Vector3 midpoint, float delta)
    {
        if (delta <= 0f)
        {
            hand.Midpoint = midpoint;
            return Vector3.Zero;
        }
        const float velocityResponse = 15f;
        const float swayResponse = 12f;
        const float transfer = 0.005f;
        const float limit = 0.046f;
        var speed = (midpoint - hand.Midpoint) / delta;
        var previous = hand.Velocity;
        hand.Velocity = previous.Lerp(speed, 1f - Mathf.Exp(-velocityResponse * delta));
        hand.Midpoint = midpoint;
        var target = (transfer * (previous - hand.Velocity) / delta).LimitLength(limit);
        hand.Inertia = hand.Inertia.Lerp(target, 1f - Mathf.Exp(-swayResponse * delta));
        return hand.Inertia;
    }

    private static void Fit(Guard guard, Vector3 a, Vector3 b, Vector3 bow, Transform3D toBay)
    {
        var middle = toBay * ((a + b) * 0.5f + bow);
        guard.A.FitDrivenCapsule(toBay * a, middle);
        guard.B.FitDrivenCapsule(middle, toBay * b);
    }
}
