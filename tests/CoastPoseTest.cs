using Godot;
using System;
using System.Threading.Tasks;

public partial class CoastPoseTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var station = new Node3D();
        station.AddChild(sea);
        Root.AddChild(station);
        sea.BindWaveBarriers(station);
        try
        {
            var point = new Vector2(-10, 37);
            var baseline = sea.SampleDrift(point);
            float depth = sea.MeanDepthAt(point), rendered = sea.SampleRenderedHeight(point);
            CheckPose(sea, point, baseline, depth, rendered, new(Basis.Identity, new(430, 9, -315)));
            CheckPose(sea, point, baseline, depth, rendered, new(new Basis(Vector3.Up, 0.82f), new(-420, -5, 270)));
            CheckReentry(station, sea);
        }
        finally { station.Free(); }
        GD.Print("Station transforms preserve world-space waterline, depth, drift and surface triangles.");
        Quit();
        return Task.CompletedTask;
    }

    private void CheckReentry(Node3D station, Ocean sea)
    {
        var initialCells = sea.ImpactCells;
        if (initialCells.Length == 0) throw new InvalidOperationException("The reference shore has no impact cells.");
        var initialEvents = sea.ImpactEvents;
        Root.RemoveChild(station);
        Root.AddChild(station);
        sea.AdvanceWaveShelter(0.6f, 0.1f);
        if (sea.ImpactCells.Length != initialCells.Length || ReferenceEquals(sea.ImpactCells, initialCells))
            throw new InvalidOperationException("Reattaching the sea did not resurvey the station's barrier geometry.");
        if (RenderingServer.GetRenderingDevice() != null && (sea.ImpactEvents == null || sea.ImpactEvents == initialEvents))
            throw new InvalidOperationException("Reattaching the sea did not renew the shoreline event target.");
    }

    private static void CheckPose(Ocean sea, Vector2 local, DriftWater baseline, float depth, float rendered, Transform3D pose)
    {
        sea.GlobalTransform = pose;
        var position = pose * new Vector3(local.X, 0, local.Y);
        var world = new Vector2(position.X, position.Z);
        var velocity = pose.Basis * new Vector3(baseline.Velocity.X, 0, baseline.Velocity.Y);
        var drift = sea.SampleDrift(world);
        const float tolerance = 0.0005f;
        if (Mathf.Abs(sea.MeanDepthAt(world) - depth) > tolerance || Mathf.Abs(sea.SampleHeight(world) - baseline.Height - position.Y) > tolerance
            || Mathf.Abs(sea.SampleRenderedHeight(world) - rendered - position.Y) > tolerance || Mathf.Abs(drift.Height - baseline.Height - position.Y) > tolerance
            || drift.Velocity.DistanceTo(new Vector2(velocity.X, velocity.Z)) > tolerance)
            throw new InvalidOperationException($"World-space water queries diverged at {world}.");
        Transform3D toCoast = ((ShaderMaterial)sea.MaterialOverride).GetShaderParameter("coast_from_world").AsTransform3D();
        float error = (toCoast * position).DistanceTo(new Vector3(local.X, 0, local.Y));
        if (error > tolerance)
            throw new InvalidOperationException($"GPU water pose error {error} m.");
    }
}
