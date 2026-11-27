using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatDeckFloodTest : AsyncSceneTest
{
    private const float Tick = 1f / 30f;
    private const float BelowRimLevel = 0.65f;
    private const float FloodLevel = 2.4f;
    private Vector2 _starboard;
    private Vector2 Port => new(-_starboard.X, _starboard.Y);
    private static readonly Vector3 CockpitEye = new(0f, 0.52f, 1.5f);
    private Transform3D _pose = Transform3D.Identity;
    private BoatDeckFlood _flood;
    private float _level;
    private float _crossSlope;

    protected override Task RunTest()
    {
        var boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        using var flood = new BoatDeckFlood(boat.DeckProfile);
        const float AftStation = 1.5f;
        _starboard = new(0.8f * boat.DeckProfile.RimAt(AftStation).X, AftStation);
        _flood = flood;
        CheckDryBelowRim();
        CheckDirectionalEntry();
        CheckRebase();
        CheckDownhillDrainage();
        boat.Free();
        GD.Print("Boat deck passed dry sole, directional ingress, signed water depth, 1,024 m rebase and downhill runoff.");
        Quit();
        return Task.CompletedTask;
    }

    private void CheckDryBelowRim()
    {
        _level = BelowRimLevel;
        Advance(45);
        Require(Depth(CockpitEye) < 0f && _flood.FilmAt(_starboard) == 0f && _flood.FilmAt(Port) == 0f,
            "The dry cockpit admitted exterior water below its gunwales.");
    }

    private void CheckDirectionalEntry()
    {
        _crossSlope = 0.69f;
        Advance(3);
        Require(_flood.SampleAccess(_starboard) > 0.5f && _flood.SampleAccess(Port) < 0.05f && Depth(CockpitEye) < 0f,
            "An overtopping wave filled across the beam before it arrived there.");
        Advance(10);
        Require(Depth(CockpitEye) > 0.12f && _flood.FilmAt(_starboard) > _flood.FilmAt(Port),
            "The connected front did not reach the middle of the cockpit.");
        _level = FloodLevel;
        _crossSlope = 0f;
        Advance(38);
        Require(Depth(CockpitEye) > 1.8f, "A full crest was clipped above the cockpit.");
    }

    private void CheckRebase()
    {
        float before = Depth(CockpitEye), film = _flood.FilmAt(Port);
        _pose = _pose.Translated(new Vector3(-1024f, 0f, 1024f));
        _flood.Advance(0f, _pose, nearby: true, Sample);
        Require(Mathf.IsEqualApprox(Depth(CockpitEye), before) && _flood.FilmAt(Port) == film,
            "The shared water depth or retained film changed at the floating origin.");
    }

    private void CheckDownhillDrainage()
    {
        _level = 0.02f;
        _pose.Basis = new Basis(Vector3.Back, Mathf.DegToRad(-20f));
        Advance(12);
        float downhill = _flood.FilmAt(_starboard), uphill = _flood.FilmAt(Port);
        GD.Print($"Runoff after 0.40 s: downhill {1000f * downhill:F1} mm, uphill {1000f * uphill:F1} mm.");
        Require(Depth(CockpitEye) < 0f && downhill > 0.006f && downhill > uphill + 0.002f,
            "Retained water did not run toward the lower side after the crest.");
        Advance(135);
        Require(_flood.FilmAt(Port) == 0f && _flood.FilmAt(_starboard) == 0f,
            "Standing water remained after the deck drained.");
    }

    private float Depth(Vector3 deckPoint)
    {
        if (!_flood.TryResolveDepth(_pose * deckPoint, Height, out float depth))
            throw new InvalidOperationException("The cockpit probe left the launch.");
        return depth;
    }

    private float Height(Vector2 point) => _level + _crossSlope * Mathf.Clamp(point.X - _pose.Origin.X, -1f, 1f);

    private void Sample(ReadOnlySpan<Vector3> rim, Span<float> depths)
    {
        for (int i = 0; i < rim.Length; i++) depths[i] = Height(new(rim[i].X, rim[i].Z)) - rim[i].Y;
    }

    private void Advance(int ticks)
    {
        for (int i = 0; i < ticks; i++) _flood.Advance(Tick, _pose, nearby: true, Sample);
    }

    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
