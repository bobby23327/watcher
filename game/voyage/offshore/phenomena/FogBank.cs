using Godot;
using System;

internal sealed class FogBank : SeaPhenomenon
{
    // Leave room for the rotated fog box inside the cleared chart radius.
    internal const float ClearanceMeters = 145f;
    internal const float DriftLimitMeters = 45f;
    private const float BelowWater = 1.5f;
    private const float DriftFactor = 0.075f;
    private const float BillowRadiansPerSecond = 0.17f;
    private const float DissipatingWind = 14f;
    private const float DissipatingRain = 12f;
    private static readonly Color DayMist = new(0.72f, 0.79f, 0.81f);
    private static readonly Color NightMist = new(0.19f, 0.26f, 0.34f);
    private readonly Node3D _root;
    private readonly MeshInstance3D _proxy;
    private readonly FogVolume _volume;
    private readonly ShaderMaterial _farMaterial;
    private readonly ShaderMaterial _nearMaterial;
    private readonly Vector3 _size;
    private readonly float _yaw;
    private readonly float _density;
    private float _centerY;
    private float _billows;

    internal FogBank(Node3D parent, Vector2 chartPosition, Random random, Vector2 windHeading)
        : base(SeaPhenomenonKind.Fog, chartPosition)
    {
        _size = new(Range(random, 90f, 180f), Range(random, 15f, 25f), Range(random, 49f, 74f));
        _yaw = Mathf.Atan2(windHeading.X, windHeading.Y) + Range(random, -0.22f, 0.22f);
        _density = Range(random, 0.69f, 0.94f);
        _billows = Range(random, 0f, Mathf.Tau);
        _root = AddRoot(parent, "DriftingFogBank");
        _root.Rotation = new(0f, _yaw, 0f);
        _farMaterial = SeaPhenomenonMeshes.Material("fog_bank_proxy");
        _farMaterial.SetShaderParameter("inverse_half_extent", new Vector3(2f, 2f, 2f) / _size);
        _proxy = new MeshInstance3D
        {
            Name = "DistantFog", Mesh = new BoxMesh { Size = _size }, MaterialOverride = _farMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = (uint)CoastalSubmersion.AirborneMask
        };
        _root.AddChild(_proxy);
        if (RenderingServer.GetRenderingDevice() == null || RenderingServer.GetCurrentRenderingMethod() != "forward_plus") return;
        _nearMaterial = SeaPhenomenonMeshes.Material("fog_bank_volume");
        _volume = new FogVolume
        {
            Name = "NearFog", Shape = RenderingServer.FogVolumeShape.Box, Size = _size,
            Material = _nearMaterial, Layers = (uint)CoastalSubmersion.AirborneMask, Visible = false
        };
        _root.AddChild(_volume);
    }

    protected override void Advance(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        if (frame.Air.WindSpeed >= DissipatingWind || frame.Air.RainRate >= DissipatingRain) Retire();
        DriftWithin(frame.Air.Velocity * (DriftFactor * environmentDelta), DriftLimitMeters);
        _billows = Mathf.PosMod(_billows + environmentDelta * BillowRadiansPerSecond, Mathf.Tau);
        _centerY = frame.Tide + _size.Y * 0.5f - BelowWater;
        _root.GlobalPosition = Point(ChartPosition - frame.ChartOrigin, _centerY);
        PresentFog(frame);
    }

    private void PresentFog(in SeaPhenomenonFrame frame)
    {
        var camera = _root.GetViewport().GetCamera3D();
        Vector3 eye = camera?.GetCameraTransform().Origin ?? frame.BoatPosition;
        Vector3 localEye = _root.ToLocal(eye);
        var environment = camera?.Environment ?? _root.GetWorld3D().Environment;
        float range = _volume != null && environment is { VolumetricFogEnabled: true } ? environment.VolumetricFogLength : 0f;
        bool inAir = eye.Y >= frame.Tide - BelowWater && Opacity > 0f;
        float extent = _size.Length() * 0.5f;
        if (_volume != null)
        {
            Vector3 outside = (localEye.Abs() - _size * 0.5f).Max(Vector3.Zero);
            _volume.Visible = inAir && range > 0f && outside.LengthSquared() <= range * range * 1.8f;
            if (_volume.Visible) Publish(_nearMaterial);
        }
        _proxy.Visible = inAir && localEye.Length() + extent > range;
        if (!_proxy.Visible) return;
        Publish(_farMaterial);
        _farMaterial.SetShaderParameter("native_fog_range", range);
        _farMaterial.SetShaderParameter("mist_pigment", DayMist.Lerp(NightMist, frame.NightFactor));
    }

    private void Publish(ShaderMaterial material)
    {
        material.SetShaderParameter("bank_density", _density * Opacity);
        material.SetShaderParameter("bank_billows", _billows);
    }

    internal float DensityAt(Vector3 chartPoint)
    {
        Vector2 horizontal = (Horizontal(chartPoint) - ChartPosition).Rotated(_yaw) * 2f;
        Vector3 point = new(horizontal.X / _size.X, (chartPoint.Y - _centerY) * 2f / _size.Y, horizontal.Y / _size.Z);
        float edge = 1f - Mathf.SmoothStep(0.55f, 1f, Horizontal(point).Length());
        float floor = Mathf.SmoothStep(-1f, -0.73f, point.Y);
        float crown = 0.88f + 0.12f * Mathf.Sin(point.X * 6.2f + point.Z * 3.5f + _billows);
        float top = 1f - Mathf.SmoothStep(-0.52f, crown, point.Y);
        float billow = Mathf.Sin(point.X * 11.1f + point.Y * 5.4f - point.Z * 7.3f - _billows);
        float streak = Mathf.Sin(point.X * 3.1f - point.Y * 8.2f + point.Z * 8.9f + _billows * 2f);
        return _density * Opacity * edge * floor * top * (0.74f + 0.16f * billow + 0.10f * streak);
    }

    internal override void Release() => FreeRoot(_root);
}
