using Godot;

public partial class BakeLittoral : ResourceBake
{
    public static readonly ShelfProfile Profile = GD.Load<ShelfProfile>("res://world/island/littoral/profile.tres");
    public const string Destination = "res://world/island/littoral/baked/";

    protected override void Bake()
    {
        Profile.Prepare();
        var terrain = new ShelfMesh();
        var substrate = terrain.Build(Profile);
        var dressing = new TidalDeposits();
        dressing.Build(Profile, terrain);
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--strandline-only") >= 0)
        {
            SaveProducts(new Godot.Collections.Dictionary { ["strandline"] = dressing.Strandline.Pack() });
            return;
        }
        var boulders = dressing.Outcrops.Commit();
        var products = new Godot.Collections.Dictionary
        {
            ["shelf"] = substrate,
            ["shelf_collision"] = substrate.CreateTrimeshShape(),
            ["outcrops"] = boulders,
            ["outcrop_collision"] = boulders.CreateTrimeshShape(),
            ["strandline"] = dressing.Strandline.Pack(),
            ["kelp"] = dressing.Kelp.Commit()
        };
        SaveProducts(products);
    }

    private void SaveProducts(Godot.Collections.Dictionary products)
    {
        foreach (string key in products.Keys)
        {
            var status = ResourceSaver.Save((Resource)products[key], Destination + key + ".res", ResourceSaver.SaverFlags.Compress);
            if (status != Error.Ok)
            {
                GD.PushError(string.Format("Could not bake {0}: {1}", key, status.ToString()));
                Quit((int)status);
                return;
            }
        }
        GD.Print("Baked sediment surface, matching collision, rock faces and tide deposits.");
        Quit();
    }
}
