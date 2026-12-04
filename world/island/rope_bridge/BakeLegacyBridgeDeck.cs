using Godot;
using System.IO;
using System.Threading.Tasks;

public partial class BakeLegacyBridgeDeck : AsyncSceneTest
{
    private const string Source = "res://world/voyage/legacy_watch/terrain/rope_bridge.tscn";
    private const string Target = "res://world/voyage/legacy_watch/terrain/bridge_deck.res";

    protected override Task RunTest()
    {
        var scene = GD.Load<PackedScene>(Source) ?? throw new InvalidDataException($"Cannot read {Source}.");
        var bridge = scene.Instantiate<CoastalRopeBridge>();
        try
        {
            var deck = bridge.BakeDeck();
            var result = ResourceSaver.Save(deck, Target, ResourceSaver.SaverFlags.Compress);
            if (result != Error.Ok) throw new IOException($"Cannot bake {Target}: {result}.");
            GD.Print($"Baked {deck.SectionCount} legacy deck batches to {Target}.");
        }
        finally { bridge.Free(); }
        Quit();
        return Task.CompletedTask;
    }
}
