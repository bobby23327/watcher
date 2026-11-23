using Godot;
using System;

public abstract partial class ResourceBake : SceneTree
{
    protected abstract void Bake();

    public sealed override void _Initialize()
    {
        try
        {
            Bake();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }
}
