using Godot;
using System;

public partial class BakeSpecies : ResourceBake
{
    public const string Output = "res://world/island/woodland/species/";

    protected override void Bake()
    {
        var status = DirAccess.MakeDirRecursiveAbsolute(Output);
        if (status != Error.Ok)
            throw new System.IO.IOException($"Cannot create the species output directory {Output} ({status}).");
        Store("red_fescue", new GrassModel().Build(GrassModel.Habit.Fescue, 4713));
        Store("marram", new GrassModel().Build(GrassModel.Habit.Tussock, 1833));
        Store("sea_thrift", new GrassModel().Build(GrassModel.Habit.Flowering, 104));
        Pine("shore_pine", 1729, 5.9f, 0.32f);
        Pine("forked_pine", 832, 4.6f, 0.2f);
        Pine("salt_pine", 1923, 3.9f, 0.44f);
        Quit();
    }

    private void Pine(string label, int seedValue, float height, float lean)
    {
        var pine = new PineModel();
        Store(label, pine.Build(seedValue, height, lean));
        Store(label + "_trunk", pine.TrunkCollision());
    }

    private void Store(string label, Resource mesh)
    {
        var error = ResourceSaver.Save(mesh, Output + label + ".res", ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok)
            throw new InvalidOperationException(string.Format("Unable to bake {0}: {1}", label, error.ToString()));
    }
}
