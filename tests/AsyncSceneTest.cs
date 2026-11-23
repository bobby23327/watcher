using Godot;
using System;
using System.Threading.Tasks;

public abstract partial class AsyncSceneTest : SceneTree
{
    public override void _Initialize() => Callable.From(RunAndReport).CallDeferred();

    protected abstract Task RunTest();

    private async void RunAndReport()
    {
        try
        {
            await RunTest();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }
}
