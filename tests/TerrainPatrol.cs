using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class TerrainPatrol : AsyncSceneTest
{
    private const int LegTimeout = 480;
    private const float Arrival = CoastalTraversal.ArrivalRadius;
    private SurveyWalker _walker;
    private SurveyCamera _rig;
    private float _metres;

    protected override async Task RunTest()
    {
        var survey = CoastalTraversal.Survey.Instantiate<Node3D>();
        Root.AddChild(survey);
        _rig = survey.GetNode<SurveyCamera>("SurveyCamera");
        _walker = _rig.Walker;
        _rig.ToggleWalk();
        _rig.SetPhysicsProcess(false);
        foreach (var profile in SiteLayout.Routes)
            await RoundTrip(profile.Station, profile.Waypoints);
        await RoundTrip("suspension approach", CoastalLayout.MainApproach);
        await RoundTrip("skerry ascent", CoastalLayout.SatelliteClimb.Select(p => p + CoastalLayout.SatelliteOrigin).ToArray());
        survey.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print($"Terrain patrol: seven round trips, {_metres:F1} metres, all waypoints reached.");
        Quit();
    }

    private async Task RoundTrip(string name, Vector3[] survey)
    {
        _walker.PlaceEye(survey[0] + Vector3.Up * 1.80f);
        for (int i = 0; i < 12; i++) await Step(Vector3.Zero);
        foreach (var point in survey.Skip(1)) await Reach(name, point);
        foreach (var point in survey.Reverse().Skip(1)) await Reach(name, point);
    }

    private async Task Reach(string route, Vector3 point)
    {
        for (int frame = 0; frame < LegTimeout; frame++)
        {
            var offset = point - _walker.GlobalPosition;
            if (SiteLayout.Horizontal(offset).Length() < Arrival && Mathf.Abs(offset.Y) < 0.65f) return;
            await Step((offset.Slide(Vector3.Up) / 0.75f).LimitLength(1f));
        }
        for (int i = 0; i < _walker.GetSlideCollisionCount(); i++)
            GD.Print($"Contact: {((Node)_walker.GetSlideCollision(i).GetCollider()).GetPath()} {_walker.GetSlideCollision(i).GetNormal()}");
        throw new InvalidOperationException($"{route} could not reach {point} from {_walker.GlobalPosition}.");
    }

    private async Task Step(Vector3 direction)
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        var previous = _walker.GlobalPosition;
        _walker.AdvanceMotion(direction, false, false, 0f, CoastalTraversal.PhysicsStep);
        _metres += _walker.GlobalPosition.DistanceTo(previous);
        _rig.Camera.GlobalPosition = _walker.EyePosition();
    }
}
