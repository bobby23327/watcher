using Godot;
using System;

public partial class Quarters : Node3D
{
    public enum Weather
    {
        BlueHour,
        Squall,
        DeadCalm,
    }

    [Export]
    public MeshInstance3D CoffeeSurface { get; set; }

    public override void _Ready()
    {
        if (!GodotObject.IsInstanceValid(CoffeeSurface))
            throw new InvalidOperationException("The quarters require their coffee surface.");
        if (!(CoffeeSurface.MaterialOverride is ShaderMaterial))
            throw new InvalidOperationException("The coffee requires its liquid shader.");
    }

    public void SetWeather(int state)
    {
        if (!Enum.IsDefined(typeof(Weather), state))
            throw new InvalidOperationException("Unknown weather for the tower quarters.");
        var liquid = (ShaderMaterial)CoffeeSurface.MaterialOverride;
        liquid.SetShaderParameter("resonating", state == (int)Weather.DeadCalm);
    }
}
