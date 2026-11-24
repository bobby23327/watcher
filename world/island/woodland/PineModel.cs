using Godot;
using System;
using System.Collections.Generic;

public partial class PineModel : RefCounted
{
    private const int TrunkSides = 11;
    public static readonly Vector3 Windward = new Vector3(-0.95f, 0, 0.3f);
    public static readonly Godot.Collections.Array<float> TrunkStations = new() { 0.0f, 0.07f, 0.19f, 0.34f, 0.49f, 0.67f, 0.8f, 0.92f, 1.0f };
    private MeshBuilder _mesh = new MeshBuilder(MeshBuilder.VertexData.WindWeighted);
    private RandomNumberGenerator _random = new RandomNumberGenerator();
    private PineSprays _needles;
    private List<Vector3> _trunk = new();
    private List<float> _trunkRadii = new();

    public ArrayMesh Build(int seedValue, float height, float lean, PineSprays.Form crown = PineSprays.Form.NeedleSprays)
    {
        _random.Seed = (ulong)seedValue;
        _needles = new PineSprays(_mesh, _random) { CrownForm = crown };
        MakeTrunk(height, lean);
        var count = _random.RandiRange(15, 19);
        for (int i = 0; i < count; i++)
        {
            var fraction = Mathf.Lerp(0.18f, 0.97f, (i + _random.Randf() * 0.67f) / count);
            var heading = Mathf.Tau * i * 0.381966f + _random.RandfRange(-0.41f, 0.41f);
            var direction = new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading));
            GrowLimb(AtHeight(fraction), direction, fraction, height);
        }
        ForkedLeader(height);
        return _mesh.Commit();
    }

    private void MakeTrunk(float height, float lean)
    {
        var bend = _random.RandfRange(-1.4f, 1.4f);
        foreach (var t in TrunkStations)
        {
            var crooked = Mathf.Sin(t * Mathf.Tau * 1.18f + bend) * 0.055f * height * Mathf.Sin(t * Mathf.Pi);
            var x = height * lean * Mathf.Pow(t, 1.3f) - 0.48f * Mathf.Sin(t * Mathf.Pi) + crooked;
            var z = height * Mathf.Sin(t * 7.3f + bend) * 0.055f * Mathf.Sin(t * Mathf.Pi);
            _trunk.Add(new Vector3(x, t * height, z));
            _trunkRadii.Add(height * Mathf.Lerp(0.049f, 0.003f, t) * (t == 0.0f ? 1.36f : 1.0f));
        }
        PineLimbs.Grow(_mesh, _trunk, _trunkRadii, TrunkSides, closeBase: true);
    }

    public ConcavePolygonShape3D TrunkCollision()
    {
        if (_trunk.Count != TrunkStations.Count)
            throw new InvalidOperationException("Generate the pine before its collider.");
        var shell = new MeshBuilder();
        PineLimbs.Grow(shell, _trunk, _trunkRadii, TrunkSides, closeBase: true);
        return shell.Commit().CreateTrimeshShape();
    }

    private Vector3 AtHeight(float level)
    {
        for (int i = 1; i < TrunkStations.Count; i++)
        {
            if (level <= TrunkStations[i])
            {
                var t = Mathf.InverseLerp(TrunkStations[i - 1], TrunkStations[i], level);
                return _trunk[i - 1].Lerp(_trunk[i], t);
            }
        }
        return _trunk[^1];
    }

    private void GrowLimb(Vector3 @base, Vector3 direction, float level, float height)
    {
        var leeward = Mathf.Clamp(0.5f - 0.5f * direction.Dot(Windward), 0.0f, 1.0f);
        var reach = height * (1.0f - 0.65f * level) * Mathf.Lerp(0.25f, 0.58f, leeward);
        reach *= _random.RandfRange(0.78f, 1.13f);
        var elbow = @base + (direction * 0.42f + Vector3.Up * _random.RandfRange(0.05f, 0.22f)) * reach;
        var end = @base + (direction * 0.91f - Windward * 0.13f + Vector3.Up * 0.31f) * reach;
        var radius = height * (1.0f - 0.65f * level) * 0.021f;
        PineLimbs.Grow(_mesh, new Vector3[] { @base, elbow, end }, new float[] { radius, (radius * 0.64f), 0.012f }, 7);
        if (level < 0.4f && leeward < 0.65f || leeward < 0.17f && level < 0.75f)
        {
            Snag(elbow, end, radius);
            return;
        }
        for (int i = 0; i < 4; i++)
        {
            var t = 0.36f + 0.15f * i;
            var foot = elbow.Lerp(end, (t - 0.34f) / 0.66f);
            foreach (float side in new Godot.Collections.Array<float> { -1.0f, 1.0f })
            {
                Lateral(foot, direction, reach, side, t);
            }
        }
        _needles.Cluster(elbow.Lerp(end, 0.78f), end, 0.38f + reach * 0.14f);
    }

    private void Lateral(Vector3 start, Vector3 direction, float reach, float side, float t)
    {
        var turn = direction.Rotated(Vector3.Up, side * _random.RandfRange(0.52f, 1.03f));
        var length = reach * (1.05f - 0.54f * t) * _random.RandfRange(0.38f, 0.68f);
        var bent = start + (turn * 0.54f + Vector3.Up * 0.02f) * length;
        var tip = start + (turn - Windward * 0.15f + Vector3.Up * _random.RandfRange(0.12f, 0.43f)) * length;
        PineLimbs.Grow(_mesh, new Vector3[] { start, bent, tip }, new float[] { 0.03f, 0.018f, 0.006f }, 5);
        _needles.Cluster(start.Lerp(bent, 0.48f), tip, 0.25f + 0.21f * length);
    }

    private void Snag(Vector3 elbow, Vector3 end, float radius)
    {
        var split = elbow.Lerp(end, 0.62f);
        var twig = split + (end - elbow).Rotated(Vector3.Up, 0.69f) * 0.41f + Vector3.Up * 0.26f;
        PineLimbs.Grow(_mesh, new Vector3[] { split, twig }, new float[] { (radius * 0.34f), 0.008f }, 5);
    }

    private void ForkedLeader(float height)
    {
        var @base = AtHeight(0.39f);
        var elbow = @base + new Vector3(-0.1f, 0.16f, 0.07f) * height;
        var tip = elbow + new Vector3(0.16f, 0.23f, 0.1f) * height;
        PineLimbs.Grow(_mesh, new Vector3[] { @base, elbow, tip }, new float[] { 0.115f, 0.073f, 0.021f }, 8);
        for (int i = 0; i < 5; i++)
        {
            var heading = new Vector3(Mathf.Cos(i * 1.67f), 0, Mathf.Sin(i * 1.67f));
            GrowLimb(elbow.Lerp(tip, i / 5.0f), heading, 0.75f + i * 0.04f, height * 0.78f);
        }
    }
}
