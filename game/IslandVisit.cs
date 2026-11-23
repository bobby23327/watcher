using Godot;
using System;

public partial class IslandVisit : Node3D
{
    protected SurveyControls Tour { get; private set; }
    public WatchStation Station { get; private set; }
    public SurveyCamera Rig { get; private set; }
    public FieldDisplay Display { get; private set; }

    public override void _Ready()
    {
        Tour = GetNode<SurveyControls>("SurveyControls");
        Station = GetNode<WatchStation>("WatchStation");
        Rig = GetNode<SurveyCamera>("SurveyCamera");
        Display = GetNode<FieldDisplay>("FieldDisplay");
        var paint = GetNode<ColorRect>("PaintFinish/ShadowGrain").Material as ShaderMaterial
            ?? throw new InvalidOperationException("The survey finish needs a shader material.");
        Rig.BindWorld(Station.RequireFixture("lighthouse_entrance"), Station.SeaHeightAt);
        Tour.Bind(Station, Rig, Display, GetNode<Node3D>("Viewpoints"), paint);
    }

    public void SetValueStudy(bool enabled) => Tour.SetValueStudy(enabled);
}
