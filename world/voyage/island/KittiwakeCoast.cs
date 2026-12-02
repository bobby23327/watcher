using Godot;

public partial class KittiwakeCoast : Node3D, IVoyageBatchedScene
{
    private static readonly NodePath[] InstallBranches =
    [
        new("BakedCoastalCollision"),
        new("Walkway"),
        new("Structure"),
        new("BakedCoastalRelief"),
        new("CoastalHabitat"),
        new("TimberLanding"),
        new("KittiwakeSupplyCrate"),
        // The skylight resolves its terrain receivers when it enters the tree.
        new("TerrainSkylight"),
    ];

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly() => new(this, InstallBranches, null);
}
