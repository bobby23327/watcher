using Godot;
using System;
using System.Collections.Generic;
using SeaState = WatchStation.SeaState;

public partial class Island : Node3D, IWindReceiver
{
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormCableSway { get; set; } = 0.24f;
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.19f;
    private HorizontalWind? _suppliedWind;
    private readonly HashSet<ShaderMaterial> _stoneMaterials = new();

    public override void _Ready()
    {
        SetWeather(SeaState.BlueHour);
    }

    public void SetWeather(SeaState state)
    {
        SetSeaAppearance(state);
        ApplyToSubtree(_suppliedWind ?? state.DefaultWind());
    }

    internal void BindStoneReflections(CoastalBathymetry survey)
    {
        _stoneMaterials.Clear();
        foreach (MeshInstance3D mesh in FindChildren("*", "MeshInstance3D", true, false))
        {
            if (!mesh.IsInGroup("detail_basalt") && !mesh.IsInGroup("detail_steps") && !mesh.IsInGroup("detail_apron")) continue;
            var material = (ShaderMaterial)mesh.MaterialOverride;
            if (!_stoneMaterials.Add(material)) continue;
            material.SetShaderParameter("stone_terrain", survey.Texture);
            material.SetShaderParameter("coastal_grid", survey.GridMapping);
            material.SetShaderParameter("stone_cell_m", survey.CellMeters);
        }
        SetNotifyTransform(true);
        UpdateStoneFrame();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && IsInsideTree() && _stoneMaterials.Count > 0)
            UpdateStoneFrame();
    }

    private void UpdateStoneFrame()
    {
        var coastFromWorld = GlobalTransform.AffineInverse();
        foreach (var material in _stoneMaterials)
            material.SetShaderParameter("stone_coast_from_world", coastFromWorld);
    }

    public void SetSeaAppearance(SeaState state)
    {
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        GetNode<MeshInstance3D>("ColumnarBasalt").SetInstanceShaderParameter("anomaly", state == SeaState.DeadCalm ? 1.0f : 0.0f);
        GetNode<Satellite>("Satellite").SetWeather(state);
    }

    public void SetWind(HorizontalWind wind)
    {
        _suppliedWind = wind;
        BendRoutes(wind);
    }

    public void ApplyWind(AirConditions air)
    {
        _suppliedWind = air.Wind;
        ApplyToSubtree(air.Wind);
    }

    private void ApplyToSubtree(HorizontalWind wind)
    {
        BendRoutes(wind);
        foreach (Node child in FindChildren("*", "", true, false))
            if (child is IWindReceiver receiver) receiver.SetWind(wind);
    }

    private void BendRoutes(HorizontalWind wind)
    {
        wind.Bend(GetNode<MeshInstance3D>("FescueLichenAndSalt"), StormGrassBend);
        foreach (var route in GetNode<Node3D>("ServiceRoutes").GetChildren())
            wind.Bend(route.GetNode<MeshInstance3D>("PowerCables"), StormCableSway);
    }
}
