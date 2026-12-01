using Godot;
using System;

public partial class BakeSpecies : ResourceBake
{
    public const string Output = "res://world/island/woodland/species/";
    private const int ShoreSeed = 1729;
    private const float ShoreHeight = 5.9f;
    private const float ShoreLean = 0.32f;
    private static readonly (string Name, int Seed, float Height, float Lean)[] Pines =
    [
        ("shore_pine", ShoreSeed, ShoreHeight, ShoreLean),
        ("forked_pine", 832, 4.6f, 0.2f),
        ("salt_pine", 1923, 3.9f, 0.44f)
    ];

    protected override void Bake()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args is ["--pine-lods"])
        {
            StorePineLods();
            Quit();
            return;
        }
        bool westHollowOnly = args switch
        {
            [] => false,
            ["--west-hollow"] => true,
            _ => throw new ArgumentException("BakeSpecies accepts only --west-hollow or --pine-lods.")
        };
        var status = DirAccess.MakeDirRecursiveAbsolute(Output);
        if (status != Error.Ok)
            throw new System.IO.IOException($"Cannot create the species output directory {Output} ({status}).");
        Store("red_fescue", new GrassModel().Build(GrassModel.Habit.Fescue, 4713));
        Store("swept_fescue", new GrassModel().Build(GrassModel.Habit.SweptFescue, 2957));
        Store("open_fescue", new GrassModel().Build(GrassModel.Habit.OpenFescue, 6301));
        Store("marram", new GrassModel().Build(GrassModel.Habit.Tussock, 1833));
        Store("sea_thrift", new GrassModel().Build(GrassModel.Habit.Flowering, 104));
        Store("bank_straw", new GrassModel().Build(GrassModel.Habit.BankStraw, 293));
        // The west hollow and the north lee share the shore pine's trunk and collider.
        Store("hollow_pine", new PineModel().Build(ShoreSeed, ShoreHeight, ShoreLean, PineSprays.Form.LayeredFans));
        if (!westHollowOnly)
            foreach (var (name, seed, height, lean) in Pines) Pine(name, seed, height, lean);
        Quit();
    }

    private void Pine(string label, int seedValue, float height, float lean)
    {
        var pine = new PineModel();
        Store(label, pine.Build(seedValue, height, lean));
        Store(label + "_trunk", pine.TrunkCollision());
    }

    private void StorePineLods()
    {
        foreach (var (name, seed, height, lean) in Pines)
            Store(name + "_lod", new PineModel().Build(seed, height, lean, PineSprays.Form.NeedleCards));
    }

    private void Store(string label, Resource mesh)
    {
        var error = ResourceSaver.Save(mesh, Output + label + ".res", ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok)
            throw new InvalidOperationException(string.Format("Unable to bake {0}: {1}", label, error.ToString()));
    }
}
