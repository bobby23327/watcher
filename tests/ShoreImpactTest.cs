using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreImpactTest : AsyncSceneTest
{
    private const float Step = 0.1f;
    private const int HoldSteps = 20;
    private Surf _surf;
    private float _height;
    private float _clock;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Reading GPU spray instances and the wash texture requires a graphics device.");
        AddCliff();
        _surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        Root.AddChild(_surf);
        _surf.BindOcean(_ => _height, Vector2.Right);
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        StepSea(0.0f);
        StepSea(0.4f);
        int struck = ActiveSites();
        if (struck == 0 || struck == Surf.BreakerSites)
            throw new InvalidOperationException("Only exposed sites along the test cliff should break.");
        float birth = LatestBirth();
        StepSea(0.46f);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!HasWash())
            throw new InvalidOperationException("A fresh impact must seed attached whitewater.");
        CheckFallingSea(birth);
        CheckCalmReset();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (HasWash())
            throw new InvalidOperationException("Calm water retained a shoreline wash source.");
        GD.Print($"Shore impacts passed: {struck} exposed sites, receding water quiet, distinct second crest.");
        Quit();
    }

    private bool HasWash() => _surf.WashTexture.GetImage().GetData().AsSpan().ContainsAnyExcept((byte)0);

    private void CheckFallingSea(float birth)
    {
        for (int i = 0; i < HoldSteps; i++)
            StepSea(0.4f - i * 0.02f);
        if (LatestBirth() != birth)
            throw new InvalidOperationException("A falling surface emitted another impact.");
        StepSea(0.4f);
        if (LatestBirth() <= birth)
            throw new InvalidOperationException("The next rising crest did not strike the cliff.");
    }

    private void AddCliff()
    {
        var rock = new StaticBody3D();
        rock.AddChild(new CollisionShape3D { Shape = new CylinderShape3D { Radius = 30.0f, Height = 8.0f } });
        Root.AddChild(rock);
    }

    private void StepSea(float elevation)
    {
        _height = elevation;
        _clock += Step;
        _surf.UpdateSeaState(_clock, 1.0f, Vector2.Zero);
    }

    private Color Strike(int site) => _surf.Multimesh.GetInstanceCustomData(site * Surf.SpraySheetsPerImpact);

    private int ActiveSites()
    {
        int total = 0;
        for (int site = 0; site < Surf.BreakerSites; site++)
            if (Strike(site).B > 0.0f)
                total++;
        return total;
    }

    private float LatestBirth()
    {
        float latest = 0.0f;
        for (int site = 0; site < Surf.BreakerSites; site++)
            if (Strike(site).B > 0.0f)
                latest = Mathf.Max(latest, Strike(site).R);
        return latest;
    }

    private void CheckCalmReset()
    {
        _surf.UpdateSeaState(_clock + Step, 0.01f, Vector2.Down);
        if (_surf.Visible || ActiveSites() != 0)
            throw new InvalidOperationException("Calm water must clear airborne impacts.");
        _clock += Step;
        StepSea(0.0f);
        StepSea(0.0f);
        if (ActiveSites() != 0)
            throw new InvalidOperationException("Returning to still water replayed a stale spray event.");
    }
}
