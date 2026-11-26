using Godot;
using System;

public partial class LanternMistScatter : OmniLight3D
{
    private const int RayCount = 5;
    private const int SamplesPerRay = 6;
    private const float InteriorReachMetres = 2.45f;
    private const float CeilingPathLimitMetres = 3;
    private const float DropletAlbedo = 0.95f;
    private static readonly StringName WeatherParameter = "marine_air";
    private static readonly StringName ExtinctionParameter = "grid_extinction";
    private static readonly StringName CalmFactorParameter = "calm_extinction_ratio";
    private FogVolume _fog;
    private ShaderMaterial _mist;
    private ILanternMistDensity _flow;
    private SpotLight3D _source;
    private PhysicsRayQueryParameters3D _shadowRay;
    private Vector2 _extinction;
    private float _calmFactor;

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null || RenderingServer.GetCurrentRenderingMethod() != "forward_plus")
        {
            Hide();
            SetPhysicsProcess(false);
            return;
        }
        _fog = GetParent<FogVolume>();
        _flow = GetNode("../LanternFlow") as ILanternMistDensity
            ?? throw new InvalidOperationException("LanternFlow must provide the published mist density.");
        _source = GetNode<SpotLight3D>("../../Beacon/LensExit");
        _mist = _fog.Material as ShaderMaterial
            ?? throw new InvalidOperationException("Mist scattering requires the marine density shader.");
        _shadowRay = new PhysicsRayQueryParameters3D { HitFromInside = true, HitBackFaces = true };
        const string scaleName = "marine_fog_scale";
        var scale = _mist.GetShaderParameter(scaleName);
        if (scale.VariantType == Variant.Type.Nil)
            scale = RenderingServer.ShaderGetParameterDefault(_mist.Shader.GetRid(), scaleName);
        if (scale.VariantType != Variant.Type.Float)
            throw new InvalidOperationException("Marine mist requires its volumetric density scale.");
        float densityScale = scale.AsSingle();
        _extinction = _mist.GetShaderParameter(ExtinctionParameter).AsVector2() * densityScale;
        _calmFactor = _mist.GetShaderParameter(CalmFactorParameter).AsSingle();
        if (!float.IsFinite(densityScale) || densityScale < 0 || densityScale > 1
            || !_extinction.IsFinite() || _extinction.X < 0 || _extinction.Y < _extinction.X
            || !float.IsFinite(_calmFactor) || _calmFactor <= 0 || _calmFactor > 1)
            throw new InvalidOperationException("Mist scattering needs valid weather extinction coefficients.");
    }

    public override void _PhysicsProcess(double delta)
    {
        var environment = GetViewport().GetCamera3D()?.Environment ?? GetWorld3D().Environment;
        if (!_source.IsVisibleInTree() || !_fog.IsVisibleInTree() || _flow.GridMix <= 0
            || environment == null || !environment.VolumetricFogEnabled)
        {
            if (Visible) LightEnergy = 0;
            Hide();
            return;
        }
        var densityScale = ExtinctionPerMetre();
        var scattered = IntegrateBeam(densityScale);
        Visible = scattered.Weight > 0;
        if (!Visible)
        {
            LightEnergy = 0;
            return;
        }
        GlobalPosition = scattered.PositionMoment / scattered.Weight;
        var intensity = _source.LightEnergy * _source.LightVolumetricFogEnergy;
        float transmitted = TransmissionToCeiling(densityScale);
        LightEnergy = intensity * scattered.Weight * transmitted * SideScatterFraction(environment.VolumetricFogAnisotropy);
        Visible = LightEnergy > 0;
        LightColor = _source.LightColor;
    }

    public override void _ExitTree()
    {
        _shadowRay?.Dispose();
        RequestReady();
    }

    private float ExtinctionPerMetre()
    {
        var weather = _mist.GetShaderParameter(WeatherParameter).AsVector2();
        return _flow.GridMix * Mathf.Lerp(_extinction.X, _extinction.Y, weather.X)
            * Mathf.Lerp(1, _calmFactor, weather.Y);
    }

    private ScatterMoment IntegrateBeam(float densityScale)
    {
        var scatter = new ScatterMoment();
        float coneCosine = Mathf.Cos(Mathf.DegToRad(_source.SpotAngle));
        float raySolidAngleFraction = (1 - coneCosine) / (2 * RayCount);
        for (int ray = 0; ray < RayCount; ray++)
        {
            // Equal solid-angle bins: one central sample and four azimuths on an outer annulus.
            float radialQuantile = ray == 0 ? 0.1f : 0.6f;
            var direction = ray == 0 ? -_source.GlobalBasis.Z.Normalized()
                : SampleDirection(ray, Mathf.Lerp(1, coneCosine, radialQuantile));
            float angularFalloff = 1 - Mathf.Pow(radialQuantile, 1 / _source.SpotAngleAttenuation);
            float distance = UnoccludedLength(_source.GlobalPosition, direction, Mathf.Min(InteriorReachMetres, _source.SpotRange));
            IntegrateRay(ref scatter, direction, distance, densityScale, raySolidAngleFraction * angularFalloff);
        }
        return scatter;
    }

    private Vector3 SampleDirection(int ray, float cosine)
    {
        float azimuth = Mathf.Tau * ray / (RayCount - 1);
        float sine = Mathf.Sqrt(Mathf.Max(0, 1 - cosine * cosine));
        Vector3 local = new(Mathf.Cos(azimuth) * sine, Mathf.Sin(azimuth) * sine, -cosine);
        return (_source.GlobalBasis * local).Normalized();
    }

    private float UnoccludedLength(Vector3 origin, Vector3 direction, float reach)
    {
        _shadowRay.From = origin;
        _shadowRay.To = origin + direction * reach;
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(_shadowRay);
        return hit.Count == 0 ? reach : hit["position"].AsVector3().DistanceTo(origin);
    }

    private float TransmissionToCeiling(float densityScale)
    {
        // The ceiling is the principal receiver. One return path estimates its extinction for the local lobe.
        Vector3 up = _fog.GlobalBasis.Y.Normalized();
        float step = UnoccludedLength(GlobalPosition, up, CeilingPathLimitMetres) / SamplesPerRay;
        float opticalDepth = 0;
        for (int sample = 0; sample < SamplesPerRay; sample++)
            opticalDepth += _flow.SampleDensity(GlobalPosition + up * ((sample + 0.5f) * step)) * densityScale * step;
        return Mathf.Exp(-opticalDepth);
    }

    private void IntegrateRay(ref ScatterMoment scatter, Vector3 direction, float length, float densityScale, float weight)
    {
        float step = length / SamplesPerRay;
        float transmittance = 1;
        for (int sample = 0; sample < SamplesPerRay; sample++)
        {
            float distance = (sample + 0.5f) * step;
            var point = _source.GlobalPosition + direction * distance;
            float extinction = _flow.SampleDensity(point) * densityScale;
            float removed = 1 - Mathf.Exp(-extinction * step);
            float rangeFade = 1 - Mathf.Pow(distance / _source.SpotRange, 4);
            float scattered = weight * DropletAlbedo * transmittance * removed * rangeFade * rangeFade;
            scatter.PositionMoment += point * scattered;
            scatter.Weight += scattered;
            transmittance *= 1 - removed;
        }
    }

    private static float SideScatterFraction(float anisotropy)
    {
        // The broad lateral lobe reaches the ceiling; the forward shaft is drawn by the volume renderer.
        float gSquared = anisotropy * anisotropy;
        return (1 - gSquared) / Mathf.Pow(1 + gSquared, 1.5f);
    }

    private struct ScatterMoment
    {
        public float Weight;
        public Vector3 PositionMoment;
    }
}
