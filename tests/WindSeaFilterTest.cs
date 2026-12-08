using Godot;
using System;
using System.Threading.Tasks;

public partial class WindSeaFilterTest : AsyncSceneTest
{
    private const int ProbeSide = 64;
    private const float NearPixelM = 0.04f;
    private const float FarPixelM = 8.0f;
    private const float MinimumRoughnessGain = 0.05f;
    private const float MaxResidualSlopeRatio = 0.12f;
    private const float WeakWindSpeedMps = 1.0f;
    private const float GaleRippleGain = 1.4f;
    private const float ShelteredExposure = 0.35f;
    private const float StillWaterRoughness = 0.038f;
    private const float RoughnessTolerance = 0.0005f;
    private const float MomentToleranceFraction = 0.02f;
    private const float MomentProbeScale = 1000.0f;
    private const float WindrowPixelM = 0.11f;
    private const float WindrowOnsetSpeedMps = 12.0f;
    private const float WindrowAspectThreshold = 2.0f;
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/wind_sea_face.gdshaderinc"
        const int VOYAGE_FACE = 1;
        const int WINDROWS = 2;
        const float WAVE_CLOCK = 2.2;
        const float VOYAGE_RANGE_M = 94.0;
        const vec2 HEADING = vec2(1.0, 0.0);
        uniform float pixel_m;
        uniform int measurement;
        uniform float wind_speed_mps;
        uniform float ripple_gain;
        uniform float storm;
        uniform float anomaly;
        uniform float exposure;

        WindFace measure_face(vec2 parcel) {
            float amplitude = wind_ripple_amplitude(wind_speed_mps, ripple_gain, anomaly);
            if (measurement == VOYAGE_FACE) {
                vec4 grain = sample_voyage_wind_grain(parcel, HEADING, WAVE_CLOCK, mat2(pixel_m));
                return voyage_wind_face(grain, voyage_wind_detail_weight(VOYAGE_RANGE_M),
                        storm, amplitude, 1.0, vec2(exposure));
            }
            return sample_near_wind_face(parcel, WAVE_CLOCK, storm, amplitude,
                    vec4(HEADING, HEADING), 1.0, vec2(exposure));
        }

        void fragment() {
            vec2 parcel = FRAGCOORD.xy * pixel_m;
            if (measurement == WINDROWS) {
                float cover = windrow_cover(parcel, HEADING, WAVE_CLOCK) * windrow_forcing(wind_speed_mps);
                COLOR = vec4(abs(dFdx(cover)), abs(dFdy(cover)), 0.0, 1.0);
            } else {
                WindFace face = measure_face(parcel);
                float glint_variance;
                COLOR = vec4(dot(face.slope, face.slope) * 1000.0, face.variance * 1000.0, wind_face_roughness(face, 0.0, glint_variance), 1.0);
            }
        }
        """;

    private enum Measurement { NearFace, VoyageFace, Windrows }
    private readonly record struct FaceReading(float SlopeEnergy, float Variance, float Roughness);
    private readonly ShaderMaterial _probe = new();
    private readonly SubViewport _field = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wind-sea filtering requires a graphics device.");
        BuildProbe();
        await CheckFilteringAndAnomaly();
        await CheckWindResponse(Measurement.NearFace);
        await CheckWindResponse(Measurement.VoyageFace);
        await CheckWindrows();
        Quit();
    }

    private async Task CheckFilteringAndAnomaly()
    {
        var near = await SampleFace(Measurement.NearFace, HorizontalWind.GaleSpeed, storm: 0.7f);
        var far = await SampleFace(Measurement.NearFace, HorizontalWind.GaleSpeed, storm: 0.7f, pixelM: FarPixelM);
        var calm = await SampleFace(Measurement.NearFace, HorizontalWind.GaleSpeed, storm: 0.7f, anomaly: 1.0f);
        GD.Print($"Resolved, subpixel and anomaly wind face: {near} / {far} / {calm}.");
        if (!(near.SlopeEnergy > 0 && far.SlopeEnergy <= MaxResidualSlopeRatio * near.SlopeEnergy
                && far.Roughness > near.Roughness + MinimumRoughnessGain))
            throw new InvalidOperationException("Subpixel slope energy must broaden the reflection as the ripple field recedes.");
        RequireStillWater(calm, "Anomaly");
    }

    private async Task CheckWindResponse(Measurement mode)
    {
        var still = await SampleFace(mode, 0.0f);
        var weak = await SampleFace(mode, WeakWindSpeedMps);
        var fair = await SampleFace(mode, HorizontalWind.FairSpeed);
        var sheltered = await SampleFace(mode, HorizontalWind.FairSpeed, exposure: ShelteredExposure);
        GD.Print($"{mode} at 0 / {WeakWindSpeedMps} / {HorizontalWind.FairSpeed} m/s: {still} / {weak} / {fair}. Sheltered: {sheltered}.");
        RequireStillWater(still, mode.ToString());
        RequireMomentScale(fair, weak, WeakWindSpeedMps / HorizontalWind.FairSpeed, $"{mode} weak wind");
        RequireMomentScale(fair, sheltered, ShelteredExposure, $"{mode} lee");
        if (!(still.Roughness < weak.Roughness && weak.Roughness < fair.Roughness))
            throw new InvalidOperationException($"{mode} roughness must grow with the ordinary wind.");

        var gale = await SampleFace(mode, HorizontalWind.GaleSpeed, storm: 1.0f);
        var drivenGale = await SampleFace(mode, HorizontalWind.GaleSpeed, rippleGain: GaleRippleGain, storm: 1.0f);
        RequireMomentScale(gale, drivenGale, GaleRippleGain, $"{mode} gale");
    }

    private static void RequireStillWater(FaceReading reading, string label)
    {
        if (!(Mathf.IsZeroApprox(reading.SlopeEnergy) && Mathf.IsZeroApprox(reading.Variance)
                && Mathf.Abs(reading.Roughness - StillWaterRoughness) < RoughnessTolerance))
            throw new InvalidOperationException($"{label} should have a smooth face without wind slope or variance.");
    }

    private static void RequireMomentScale(FaceReading baseline, FaceReading reading, float amplitude, string label)
    {
        float ratio = amplitude * amplitude;
        if (!(MomentMatches(reading.SlopeEnergy, baseline.SlopeEnergy * ratio)
                && MomentMatches(reading.Variance, baseline.Variance * ratio)))
            throw new InvalidOperationException($"{label} wind moments should scale by {ratio:F4}: {baseline} to {reading}.");
    }

    private static bool MomentMatches(float value, float expected) =>
        expected > 0.0f && Mathf.Abs(value - expected) <= expected * MomentToleranceFraction;

    private async Task CheckWindrows()
    {
        _probe.SetShaderParameter("measurement", (int)Measurement.Windrows);
        _probe.SetShaderParameter("wind_speed_mps", WindrowOnsetSpeedMps);
        var onset = await SamplePatch(WindrowPixelM);
        _probe.SetShaderParameter("wind_speed_mps", HorizontalWind.GaleSpeed);
        var gale = await SamplePatch(WindrowPixelM);
        GD.Print($"Windrow along/across gradients at onset and gale: {onset}, {gale}.");
        if (!onset.IsZeroApprox() || gale.X <= 0 || gale.Y < WindrowAspectThreshold * gale.X)
            throw new InvalidOperationException("Only gale foam should present elongated, wind-aligned convergence lines.");
    }

    private void BuildProbe()
    {
        _field.Size = new Vector2I(ProbeSide, ProbeSide);
        _field.Disable3D = true;
        _field.UseHdr2D = true;
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(_field);
        _probe.Shader = new Shader { Code = ProbeShader };
        _probe.SetShaderParameter("wind_sea_detail", GD.Load<Texture2D>("res://world/weather/wind_sea_detail.res"));
        _probe.SetShaderParameter("breakup", GD.Load<Texture2D>("res://world/weather/marine_noise.tres"));
        _field.AddChild(new ColorRect { Size = (Vector2)_field.Size, Material = _probe });
    }

    private async Task<FaceReading> SampleFace(Measurement mode, float windSpeed, float rippleGain = 1.0f,
        float storm = 0.0f, float anomaly = 0.0f, float exposure = 1.0f, float pixelM = NearPixelM)
    {
        _probe.SetShaderParameter("measurement", (int)mode);
        _probe.SetShaderParameter("wind_speed_mps", windSpeed);
        _probe.SetShaderParameter("ripple_gain", rippleGain);
        _probe.SetShaderParameter("storm", storm);
        _probe.SetShaderParameter("anomaly", anomaly);
        _probe.SetShaderParameter("exposure", exposure);
        var mean = await SamplePatch(pixelM);
        return new(mean.X / MomentProbeScale, mean.Y / MomentProbeScale, mean.Z);
    }

    private async Task<Vector3> SamplePatch(float pixelM)
    {
        _probe.SetShaderParameter("pixel_m", pixelM);
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _field.GetTexture().GetImage();
        var sum = Vector3.Zero;
        for (int y = 0; y < ProbeSide; y++)
        for (int x = 0; x < ProbeSide; x++)
        {
            var sample = image.GetPixel(x, y);
            sum += new Vector3(sample.R, sample.G, sample.B);
        }
        return sum / (ProbeSide * ProbeSide);
    }
}
