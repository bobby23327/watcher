using Godot;
using System;
using SeaState = WatchStation.SeaState;

public partial class Quarters : Node3D
{
    [Export]
    public MeshInstance3D CoffeeSurface { get; set; }

    public override void _Ready()
    {
        if (!GodotObject.IsInstanceValid(CoffeeSurface))
            throw new InvalidOperationException("The quarters require their coffee surface.");
        if (!(CoffeeSurface.MaterialOverride is ShaderMaterial))
            throw new InvalidOperationException("The coffee requires its liquid shader.");
    }

    public void SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown quarters sea state.");
        var liquid = (ShaderMaterial)CoffeeSurface.MaterialOverride;
        liquid.SetShaderParameter("resonating", state == SeaState.DeadCalm);
    }
}
