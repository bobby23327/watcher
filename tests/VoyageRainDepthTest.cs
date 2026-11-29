using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageRainDepthTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        var coasts = new VoyageStreaming { Name = "Sectors" };
        var facilities = GD.Load<PackedScene>("res://world/voyage/legacy_watch/facilities.tscn").Instantiate<Node3D>();
        var shaft = facilities.GetNode<MeshInstance3D>("LighthouseSite/Lighthouse/Shaft");
        var localRoof = new MeshInstance3D { Mesh = new BoxMesh() };
        var unrelated = new MeshInstance3D { Mesh = new BoxMesh() };
        var otherCoasts = new VoyageStreaming { Name = "OtherSectors" };
        station.AddChild(localRoof);
        otherCoasts.AddChild(unrelated);
        Root.AddChild(station);
        Root.AddChild(coasts);
        Root.AddChild(otherCoasts);
        coasts.AddChild(facilities);
        using (var depth = new RainDepthLayers(station.Ocean.Rain, [], []))
        {
            depth.FlushChanges();
            depth.SynchronizeStatic();
            Require(Tagged(localRoof) && !Tagged(shaft) && !Tagged(unrelated), "Unbound geometry crossed the station scope.");
            VerifyBinding(depth, coasts, facilities, shaft);
            Require(Tagged(localRoof) && !Tagged(unrelated), "Voyage binding changed the independent station scope.");
        }
        station.Free();
        coasts.Free();
        otherCoasts.Free();
        GD.Print("Legacy lighthouse entered rain depth, invalidated on visibility changes, and restored its layers on unload.");
        Quit();
        return Task.CompletedTask;
    }

    private static void VerifyBinding(RainDepthLayers depth, VoyageStreaming coasts, Node3D facilities, MeshInstance3D shaft)
    {
        uint authoredLayers = shaft.Layers;
        depth.BindVoyageCoasts(coasts);
        Require(depth.FlushChanges().Stationary, "Binding installed scenery did not request a rain depth refresh.");
        depth.SynchronizeStatic();
        Require(Tagged(shaft), "The streamed lighthouse did not enter the rain capture.");
        facilities.Hide();
        Require(depth.FlushChanges().Stationary, "Hidden coast scenery did not invalidate rain depth.");
        facilities.Show();
        Require(depth.FlushChanges().Stationary, "Restored coast visibility did not invalidate rain depth.");
        coasts.RemoveChild(facilities);
        Require(depth.FlushChanges().Stationary && shaft.Layers == authoredLayers, "Unloaded scenery kept a rain-layer bit.");
        coasts.AddChild(facilities);
        Require(depth.FlushChanges().Stationary, "Reinstalled scenery did not request a rain depth refresh.");
        depth.SynchronizeStatic();
        Require(Tagged(shaft), "Reinstalled scenery failed to reenter rain depth.");
        VerifyScopeReentry(depth, coasts, shaft, authoredLayers);
        depth.UnbindVoyageCoasts(coasts);
        Require(depth.FlushChanges().Stationary && shaft.Layers == authoredLayers, "Unbinding did not restore installed scenery.");
    }

    private static void VerifyScopeReentry(RainDepthLayers depth, VoyageStreaming coasts, MeshInstance3D shaft, uint authoredLayers)
    {
        var parent = coasts.GetParent();
        parent.RemoveChild(coasts);
        Require(depth.FlushChanges().Stationary && shaft.Layers == authoredLayers, "The departed coast kept a rain-layer bit.");
        parent.AddChild(coasts);
        Require(depth.FlushChanges().Stationary, "The returning coast did not invalidate rain depth.");
        depth.SynchronizeStatic();
        Require(Tagged(shaft), "The returning coast failed to reenter rain depth.");
    }

    private static bool Tagged(GeometryInstance3D source) => (source.Layers & RainDepthLayers.StaticLayer) != 0;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
