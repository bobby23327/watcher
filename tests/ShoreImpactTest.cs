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
        var sand = new StaticBody3D();
        sand.AddToGroup("footstep_sand");
        sand.AddChild(new CollisionShape3D { Shape = GD.Load<Shape3D>("res://world/island/littoral/baked/shelf_collision.res") });
        Root.AddChild(sand);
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
        CheckSwashCrossings();
        _surf.UpdateSeaState(_clock + Step, 0.01f, Vector2.Down);
        for (int i = 0; i < Surf.BeachSites; i++)
            if (SandStrike(i).B != 0) throw new InvalidOperationException("Dead calm retained a beach splash.");
        CheckWeatherDensity();
        CheckOverlappingFlights();
        _surf.UpdateSeaState(_clock + Step, 0.01f, Vector2.Down);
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

    private int SandSlot(int index) => Surf.BreakerSites * Surf.SpraySheetsPerImpact + index * Surf.BeachSheets;
    private Color SandStrike(int site) => _surf.Multimesh.GetInstanceCustomData(SandSlot(site));

    private void CheckSwashCrossings()
    {
        StepSea(-2.5f);
        var births = new float[Surf.BeachSites];
        int strikes = 0;
        for (int step = 1; step <= 32; step++)
        {
            float previous = _height;
            StepSea(-2.5f + step * 0.125f);
            for (int site = 0; site < births.Length; site++)
            {
                var hit = SandStrike(site);
                if (hit.B <= 0 || hit.R == births[site]) continue;
                float ground = _surf.Multimesh.GetInstanceTransform(SandSlot(site)).Origin.Y;
                if (!(births[site] == 0 && previous <= ground && ground < _height && Mathf.IsEqualApprox(ground, hit.G)
                    && hit.B <= Surf.MaxSandLaunchMps && hit.R >= _clock - Step - 1e-5f && hit.R <= _clock))
                    throw new InvalidOperationException("Sand spray must start at the advancing wet/dry crossing.");
                births[site] = hit.R;
                strikes++;
            }
        }
        if (strikes < Surf.BeachSites / 2) throw new InvalidOperationException($"Only {strikes} sand contacts crossed the tide.");
        for (int step = 1; step <= 32; step++) StepSea(1.5f - step * 0.125f);
        for (int site = 0; site < births.Length; site++)
            if (SandStrike(site).B > 0 && SandStrike(site).R != births[site]) throw new InvalidOperationException("Retreating sand emitted spray.");
        GD.Print($"Beach swash: {strikes} sampled bed crossings, no new spray on retreat.");
    }

    private void CheckWeatherDensity()
    {
        var dry = CountSheets(0, 0);
        var wind = CountSheets(18, 0);
        var rain = CountSheets(0, 40);
        var gale = CountSheets(18, 40);
        if (!(wind.X > dry.X && wind.Y > dry.Y && rain.X > dry.X && rain.Y > dry.Y
            && gale.X > Math.Max(wind.X, rain.X) && gale.Y > Math.Max(wind.Y, rain.Y)))
            throw new InvalidOperationException($"The same crest must throw more independent sheets with wind or rain: {dry}, {wind}, {rain}, {gale}.");
        GD.Print($"Identical crest active sheets (rock, sand), dry={dry}, wind={wind}, rain={rain}, both={gale}.");
    }

    private Vector2I CountSheets(float wind, float rain)
    {
        _surf.BindAtmosphere(_ => new AirConditions(240, wind, rain));
        _clock += Step;
        _surf.UpdateSeaState(_clock, 0.01f, Vector2.Down);
        StepSea(-1f);
        StepSea(1f);
        int rockSlots = Surf.BreakerSites * Surf.SpraySheetsPerImpact;
        var total = Vector2I.Zero;
        int primary = rockSlots + Surf.BeachSites * Surf.BeachSheets;
        for (int slot = 0; slot < primary; slot++)
            if (_surf.Multimesh.GetInstanceCustomData(slot).B > 0)
            {
                if (slot < rockSlots) total.X++;
                else total.Y++;
            }
        return total;
    }

    private void CheckOverlappingFlights()
    {
        _surf.UpdateSeaState(_clock += Step, 0.01f, Vector2.Down);
        StepSea(-1f);
        var births = new float[3];
        int site = 0;
        for (int hit = 0; hit < births.Length; hit++)
        {
            var weather = new AirConditions(240, hit * 9, hit * 20);
            _surf.BindAtmosphere(_ => weather);
            StepSea(0.7f);
            if (hit == 0)
                while (site < Surf.BreakerSites && Strike(site).B <= 0) site++;
            if (site == Surf.BreakerSites) throw new InvalidOperationException("The overlap test requires an exposed rock.");
            births[hit] = Strike(site).R;
            if (hit < births.Length - 1)
                for (int frame = 0; frame < 8; frame++) StepSea(-1f);
        }
        var material = (ShaderMaterial)_surf.MaterialOverride;
        var sites = material.GetShaderParameter("tail_sites").AsInt32Array();
        var air = material.GetShaderParameter("impact_air").AsVector4Array();
        int primary = Surf.BreakerSites * Surf.SpraySheetsPerImpact + Surf.BeachSites * Surf.BeachSheets;
        int retained = 0;
        for (int slot = primary; slot < _surf.Multimesh.VisibleInstanceCount; slot += Surf.SpraySheetsPerImpact)
        {
            int tail = (slot - primary) / Surf.SpraySheetsPerImpact;
            if (sites[tail] != site) continue;
            var launch = _surf.Multimesh.GetInstanceCustomData(slot);
            var weather = air[Surf.BreakerSites + Surf.BeachSites + tail];
            if (launch.R == births[0] && weather.W == 0) retained |= 1;
            if (launch.R == births[1] && Mathf.IsEqualApprox(weather.W, 0.5f)) retained |= 2;
        }
        if (retained != 3) throw new InvalidOperationException("A third crest replaced an earlier flight or its launch weather.");
    }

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
