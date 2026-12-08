using Godot;

public partial class Weather
{
    private const string ShelfMistScene = "res://world/weather/fog/shelf_sea_mist.tscn";
    private const float MistGridStepMeters = 12f;
    private const float MistSeaLevelStepMeters = 0.15f;
    private const float MistBoxCenterAboveSea = 14f;
    private const float MistTopMeters = 28f;
    private const float MistFrontFeatherMeters = 100f;
    // The front's bends add at most 0.47 metres of lateral slope per metre of travel.
    private const float MistDistanceGradientBound = 1.12f;
    private static readonly StringName MistSeaLevel = "shelf_sea_level";
    private static readonly StringName MistObserverRise = "shelf_observer_rise";
    private static readonly StringName MistRoofDepth = "shelf_roof_depth_valid";
    private static readonly StringName[] MistRiseParameters =
        ["coast_from_world", "hill_chart_axes", "hill_chart_offset", "offshore_rise_m", ..VoyageOffshoreRiseCoast.ShaderInputs,
            "voyage_open_water", "coastal_grid", "coastal_bed"];
    private FogVolume _shelfMist;
    private ShaderMaterial _shelfAir;
    private Vector4 _mistFront, _mistMotion, _publishedMistFront, _publishedMistMotion;
    private Vector3? _mistAnchor;
    private (float Sea, float Rise)? _mistWaterline;
    private Vector3 _mistSize;
    private (Transform3D Pose, Vector2 Origin, float Rise, bool Voyage)? _mistWaterFrame;
    private float _mistRadius;
    private bool _mistDeviceChecked, _mistBound;
    private bool? _mistHasRoofDepth;

    private void SetCloudWallMistField(Vector4 front, Vector4 motion)
    {
        _mistFront = front;
        _mistMotion = motion;
        if (front.W <= 0f)
        {
            HideShelfMist();
            return;
        }
        if (_mistDeviceChecked) return;
        _mistDeviceChecked = true;
        if (RenderingServer.GetRenderingDevice() == null) return;
        var scene = GD.Load<PackedScene>(ShelfMistScene) ?? throw new System.InvalidOperationException($"Missing {ShelfMistScene}.");
        _shelfMist = scene.Instantiate<FogVolume>();
        _shelfAir = _shelfMist.Material as ShaderMaterial ?? throw new System.InvalidOperationException("Cloud wall mist requires a fog material.");
        _mistSize = _shelfMist.Size;
        _mistRadius = 0.5f * Mathf.Min(_shelfMist.Size.X, _shelfMist.Size.Z);
        AddChild(_shelfMist);
    }

    private void UpdateCloudWallMistView(Vector3 eye)
    {
        if (_shelfMist == null || _mistFront.W <= 0f) return;
        var environment = _air.Environment;
        float localSea = MeanWaterLevelAt(eye);
        if (!environment.VolumetricFogEnabled || !ShelfMistInView(eye, localSea, environment.VolumetricFogLength))
        {
            HideShelfMist();
            return;
        }
        if (!_mistBound)
        {
            Rain.BindShelfMist(_shelfAir);
            _mistBound = true;
            _shelfMist.Visible = true;
        }
        float tide = _sea.GlobalPosition.Y + _sea.TideLevel;
        float rise = _sea.OffshoreRiseMeters;
        PublishShelfWater(localSea, localSea - tide, rise);
        PlaceShelfMist(eye, tide + 0.5f * rise);
        PublishShelfMist();
    }

    private void PublishShelfWater(float localSea, float localRise, float rise)
    {
        if (_mistWaterline != (localSea, localRise))
        {
            _shelfAir.SetShaderParameter(MistSeaLevel, localSea);
            _shelfAir.SetShaderParameter(MistObserverRise, localRise);
            _mistWaterline = (localSea, localRise);
        }
        var frame = (_sea.GlobalTransform, _voyageOrigin, rise, _sea.VoyageOpenWaterEnabled);
        if (_mistWaterFrame == frame) return;
        if (_mistWaterFrame?.Rise != rise) _shelfMist.Size = _mistSize + Vector3.Up * rise;
        var water = (ShaderMaterial)_sea.MaterialOverride;
        foreach (var parameter in MistRiseParameters)
        {
            using var value = water.GetShaderParameter(parameter);
            _shelfAir.SetShaderParameter(parameter, value);
        }
        _mistWaterFrame = frame;
    }

    private bool ShelfMistInView(Vector3 eye, float sea, float fogReach)
    {
        float aboveSea = eye.Y - sea;
        if (aboveSea < -3f || aboveSea > MistTopMeters + fogReach) return false;
        float reach = Mathf.Min(fogReach, _mistRadius);
        return CloudWallDistanceAt(eye) <= MistFrontFeatherMeters + MistDistanceGradientBound * reach;
    }

    private void PlaceShelfMist(Vector3 eye, float sea)
    {
        var next = new Vector3(Mathf.Snapped(eye.X, MistGridStepMeters), Mathf.Snapped(sea, MistSeaLevelStepMeters),
            Mathf.Snapped(eye.Z, MistGridStepMeters));
        if (_mistAnchor == next) return;
        _shelfMist.GlobalPosition = next + Vector3.Up * MistBoxCenterAboveSea;
        _mistAnchor = next;
    }

    private void PublishShelfMist()
    {
        if (_publishedMistFront != _mistFront) _shelfAir.SetShaderParameter(WallFrontUniform, _mistFront);
        if (_publishedMistMotion != _mistMotion) _shelfAir.SetShaderParameter(WallMotionUniform, _mistMotion);
        _publishedMistFront = _mistFront;
        _publishedMistMotion = _mistMotion;
        bool depth = Rain.Emitting;
        if (_mistHasRoofDepth != depth) _shelfAir.SetShaderParameter(MistRoofDepth, depth);
        _mistHasRoofDepth = depth;
    }

    private void HideShelfMist()
    {
        if (!_mistBound) return;
        _shelfMist.Visible = false;
        Rain.UnbindShelfMist(_shelfAir);
        _mistBound = false;
    }
}
