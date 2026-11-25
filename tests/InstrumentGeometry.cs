using Godot;
using System;
using System.Threading.Tasks;

public partial class InstrumentGeometry : AsyncSceneTest
{
    private static readonly Vector2[] AnchorSeats = {
        new(-2.97f,-3.015f), new(4.13f,-1.58f), new(2.80f,3.35f), new(-3.03f,3.05f)
    };
    private const float FaceRadius = 3.57f;
    private const float FaceDepth = 1.39f;
    private const float MaximumCastError = 0.024f;
    private int _checks;
    private float _largestError;
    private readonly CapsuleShape3D _walker = new() { Radius = 0.24f, Height = 1.72f };

    protected override async Task RunTest()
    {
        var rock = AddBedrock();
        await Synced();
        var field = GD.Load<PackedScene>("res://world/instruments/instruments.tscn").Instantiate<Instruments>();
        VerifyBedrock(field.GetNode<Node3D>("CalibrationNeedle").Transform);
        rock.Free();
        Root.AddChild(field);
        field.Needle.SetProcess(false);
        await Synced();
        await VerifyMirror(field.Mirror);
        VerifyBunker(field.GetNode<Node3D>("WeatherShelter"));
        VerifyLattice(field.Needle);
        await VerifyBearings(field.Needle);
        await WalkFromPatrolToLadder(field.Needle);
        GD.Print($"Instrument geometry: {_checks} checks, maximum dish error {_largestError:F4} m.");
        Quit();
    }

    private StaticBody3D AddBedrock()
    {
        var rock = new StaticBody3D();
        rock.AddChild(new CollisionShape3D { Shape = GD.Load<Shape3D>("res://world/island/meshes/cliff_collision.res") });
        Root.AddChild(rock);
        return rock;
    }

    private async Task Synced()
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private void VerifyBedrock(Transform3D mastOrigin)
    {
        foreach (var seat in AnchorSeats)
            VerifyRockFootprint(mastOrigin, seat, -.495f, .275f);
        foreach (float x in new[] { -1.74f, 1.74f })
        foreach (float z in new[] { -1.74f, 1.74f })
            VerifyRockFootprint(mastOrigin, new Vector2(x,z), x<0 ? -1.05f : -.55f, .46f);
    }

    private void VerifyRockFootprint(Transform3D mastOrigin, Vector2 seat, float bottom, float top)
    {
        foreach (float x in new[] { -.30f, 0f, .30f })
        foreach (float z in new[] { -.30f, 0f, .30f })
        {
            var pin = mastOrigin * new Vector3(seat.X+x, 0, seat.Y+z);
            float level = WorldHit(pin+Vector3.Up*3, pin+Vector3.Down*26).Y - mastOrigin.Origin.Y;
            Require(level > bottom && level < top, $"Footing overhang or burial at {pin}: {level}");
        }
    }

    private async Task VerifyMirror(AcousticMirror mirror)
    {
        Node3D casting = mirror.Cradle.GetNode<Node3D>("AcousticReflector");
        foreach (float pitch in new[] { AcousticMirror.MinimumDepression, -7.0f, AcousticMirror.MaximumDepression })
        {
            mirror.DepressionDegrees = pitch;
            await Synced();
            var fixedShaft = mirror.ToGlobal(new Vector3(.92f,4.72f,1.42f));
            var mobileBoss = casting.ToGlobal(new Vector3(.92f,-.02f,1.42f));
            Require(fixedShaft.DistanceTo(mobileBoss) < .001f, $"Trunnion moved at {pitch} degrees");
            foreach (float radius in new[] { .72f, 1.43f, 2.25f, 3.38f })
            for(int segment=0; segment<7; segment++) CheckDishPoint(casting,radius,(segment+.31f)*Mathf.Tau/7);
            ClearCapsule(mirror,new Vector3(0,1.36f,1.45f),"central counterfort recess");
        }
    }

    private void CheckDishPoint(Node3D casting, float radius, float angle)
    {
        var surface = new Vector3(radius*Mathf.Cos(angle),radius*Mathf.Sin(angle),-FaceDepth*Mathf.Pow(radius/FaceRadius,2));
        var hit = LocalHit(casting,surface+Vector3.Forward*.31f,surface+Vector3.Back*.31f);
        float difference = hit.DistanceTo(surface);
        _largestError = Mathf.Max(_largestError,difference);
        Require(difference < MaximumCastError, $"Dish surface error {difference} at {surface}");
    }

    private void VerifyBunker(Node3D shelter)
    {
        var slit = LocalHit(shelter,new Vector3(1.50f,1.66f,2.65f),new Vector3(1.50f,1.66f,1.21f));
        Require(Mathf.Abs(slit.Z-1.65f)<.015f,"Scope glass intrusion");
        var hatch = LocalHit(shelter,new Vector3(-.19f,1.38f,2.65f),new Vector3(-.19f,1.38f,1.70f));
        Require(Mathf.Abs(hatch.Z-2.096f)<.018f,"Hatch front contact");
        for(int step=0;step<3;step++)
        {
            var tread = new Vector3(-.70f,.77f,2.95f-.34f*step);
            float height = LocalHit(shelter,tread,tread+Vector3.Down).Y;
            Require(Mathf.Abs(height-(.025f+.135f*step)) < .012f,$"Tread {step} at {height}");
        }
    }

    private void VerifyLattice(NeedleMotion mast)
    {
        for(int i=0;i<8;i++) ClearCapsule(mast,new Vector3(-2.45f+i*.24f,1.02f,0),"west service gate");
        foreach(float height in new[] { 8.98f,14.05f })
        {
            ClearCapsule(mast,new Vector3(0,height,.23f),"inspection-deck hatch");
            var edge = new Vector3(.78f,height+.32f,.12f);
            float top = LocalHit(mast,edge,edge+Vector3.Down*.64f).Y;
            Require(Mathf.Abs(top-height-.08f)<.012f,"Platform rim differs from visual mesh");
        }
        var chordRay = new Vector3(-2.3f,2.10f,-1.60f);
        Require(LocalHit(mast,chordRay,chordRay+Vector3.Right).X < -1.58f,"Tapered west chord absent");
        VerifyTieRods(mast);
        foreach (float x in new[] { -1.74f, 1.74f })
        foreach (float z in new[] { -1.74f, 1.74f })
        {
            var toe = new Vector3(x+.055f, -1.6f, z+.026f);
            float actual = LocalHit(mast, toe, toe + Vector3.Up*1.4f).Y;
            Require(Mathf.Abs(actual-(x<0 ? -1.05f : -.55f)) < .012f, "Mast footing toe differs from bedrock survey");
        }
    }

    private void VerifyTieRods(Node3D mast)
    {
        foreach(var seat in AnchorSeats)
        {
            var basePoint = new Vector3(seat.X,.38f,seat.Y);
            var mastWidth = Mathf.Lerp(.77f,.62f,(12.30f-11.80f)/(14.02f-11.80f));
            var mastPoint = new Vector3(Mathf.Sign(seat.X)*mastWidth,12.30f,Mathf.Sign(seat.Y)*mastWidth);
            Vector3 cable = basePoint.Lerp(mastPoint,.155f);
            Vector3 hit = LocalHit(mast,cable+Vector3.Left*.32f,cable+Vector3.Right*.32f);
            Require(hit.DistanceTo(cable)<.088f,"Guy marker lost tension member");
            var pad = new Vector3(seat.X+.25f,1.1f,seat.Y);
            Require(Mathf.Abs(LocalHit(mast,pad,pad+Vector3.Down*1.2f).Y-.275f)<.01f,"Anchor pad upper surface");
        }
    }

    private async Task VerifyBearings(NeedleMotion mast)
    {
        foreach (var weather in Enum.GetValues<WatchStation.SeaState>())
        {
            mast.SetWeather(weather);
            foreach(float elapsed in new[] { .12f, .65f, 3.5f })
            {
                mast.AdvanceCalibration(elapsed);
                await Synced();
                CheckJournal(mast.OuterAxle);
                CheckJournal(mast.MiddleAxle);
                CheckJournal(mast.InnerAxle);
                var meridian=mast.OuterAxle.GetNode<Node3D>("OuterFrame/OuterMeridian");
                var radialPoint=new Vector3(1.31f*Mathf.Cos(.79f),1.31f*Mathf.Sin(.79f),0);
                var rim=LocalHit(meridian,radialPoint + Vector3.Back*.25f,radialPoint + Vector3.Forward*.25f);
                Require(rim.Z>.035f && rim.Z<.08f,"Moving ring and contact diverged");
            }
        }
    }

    private void CheckJournal(Node3D axle)
    {
        var fixedAxis = axle.GetParent<Node3D>().GlobalBasis.X.Normalized();
        Require(fixedAxis.Dot(axle.GlobalBasis.X.Normalized())>.99999f,$"{axle.Name} left its bearings");
    }

    private async Task WalkFromPatrolToLadder(NeedleMotion mast)
    {
        AddBedrock();
        Root.AddChild(GD.Load<PackedScene>("res://world/island/routes/east.tscn").Instantiate());
        var route=GD.Load<RouteProfile>("res://world/island/routes/east.tres");
        var walker=GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(walker);
        var start=route.SurveyedWaypoints()[^2];
        var sill=route.SurveyedWaypoints()[^1];
        var ladder=mast.ToGlobal(new Vector3(-.08f,.077f,.22f));
        walker.PlaceEye(start + Vector3.Up * 1.73f);
        for (int settle=0; settle<12; settle++) await WalkStep(walker,Vector3.Zero);
        foreach (var point in new[] { sill, ladder, sill, start }) await Reach(walker,point);
    }

    private async Task Reach(SurveyWalker walker, Vector3 goal)
    {
        const int maximumTicks=300;
        const float arrival=.14f;
        for (int tick=0; tick<maximumTicks; tick++)
        {
            Vector3 displacement=(goal-walker.GlobalPosition).Slide(Vector3.Up);
            if (displacement.Length()<arrival && Mathf.Abs(goal.Y-walker.GlobalPosition.Y)<.17f)
            {
                Require(walker.IsOnFloor(),"Player lost support on east access");
                return;
            }
            await WalkStep(walker,(displacement/.4f).LimitLength(1f));
        }
        throw new InvalidOperationException($"East access blocked reaching {goal} from {walker.GlobalPosition}");
    }

    private async Task WalkStep(SurveyWalker walker, Vector3 direction)
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        walker.AdvanceMotion(direction,false,false,0f,1f/Engine.PhysicsTicksPerSecond);
    }

    private Vector3 LocalHit(Node3D part, Vector3 start, Vector3 end)
        => part.ToLocal(WorldHit(part.ToGlobal(start),part.ToGlobal(end)));

    private Vector3 WorldHit(Vector3 start, Vector3 end)
    {
        var query=PhysicsRayQueryParameters3D.Create(start,end);
        var hit=Root.World3D.DirectSpaceState.IntersectRay(query);
        if(hit.Count==0) throw new InvalidOperationException($"No collision on ray {start} -> {end}");
        return hit["position"].AsVector3();
    }

    private void ClearCapsule(Node3D part, Vector3 center, string opening)
    {
        var shape=new PhysicsShapeQueryParameters3D { Shape=_walker, Transform=new Transform3D(part.GlobalBasis,part.ToGlobal(center)) };
        Require(Root.World3D.DirectSpaceState.IntersectShape(shape,1).Count==0,$"Player capsule blocked in {opening} at {center}");
    }

    private void Require(bool condition, string message)
    {
        if(!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
