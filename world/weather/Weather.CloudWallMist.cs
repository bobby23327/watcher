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
    private static readonly StringName MistRoofDepth = "shelf_roof_depth_valid";
    private FogVolume _shelfMist;
    private ShaderMaterial _shelfAir;
    private Vector4 _mistFront, _mistMotion, _publishedMistFront, _publishedMistMotion;
    private Vector3? _mistAnchor;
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
        _mistRadius = 0.5f * Mathf.Min(_shelfMist.Size.X, _shelfMist.Size.Z);
        AddChild(_shelfMist);
    }

    private void UpdateCloudWallMistView(Vector3 eye)
    {
        if (_shelfMist == null || _mistFront.W <= 0f) return;
        var environment = _air.Environment;
        float sea = _sea.GlobalPosition.Y + _sea.TideLevel;
        if (!environment.VolumetricFogEnabled || !ShelfMistInView(eye, sea, environment.VolumetricFogLength))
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
        PlaceShelfMist(eye, sea);
        PublishShelfMist();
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
        if (_mistAnchor?.Y != next.Y) _shelfAir.SetShaderParameter(MistSeaLevel, next.Y);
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
