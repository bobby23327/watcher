using Godot;
using System;

public partial class BoatBilgeView : Node3D
{
    private const float MinimumGravity = 0.01f;
    private const float CubicMetersPerLiter = 0.001f;
    private const int SurfaceSearchSteps = 18;
    private const float MinimumProjectedWidthMeters = 0.00001f;
    private const float PumpVolumeDb = -16f;
    private static readonly Aabb Well = new(new(-0.68f, 0.012f, -0.255f), new(1.36f, 0.44f, 0.51f));
    private static readonly float WellCapacityCubicMeters = Well.Size.X * Well.Size.Y * Well.Size.Z;
    private static readonly StringName SurfaceFrameParameter = "well_from_surface";
    private static readonly StringName FlowParameter = "flow_scale";
    private static readonly StringName CycleParameter = "flow_cycle";

    private MeshInstance3D _surface;
    private MeshInstance3D _jet;
    private AudioStreamPlayer3D _pump;
    private ShaderMaterial _waterMaterial;
    private ShaderMaterial _jetMaterial;
    private Vector3 _surfaceUp = Vector3.Up;
    private float _surfaceLiters;
    private float _flowScale;
    private float _flowCycle;

    public override void _Ready()
    {
        _surface = GetNode<MeshInstance3D>("Surface");
        _jet = GetNode<MeshInstance3D>("Discharge");
        _pump = GetNode<AudioStreamPlayer3D>("PumpVoice");
        _waterMaterial = (ShaderMaterial)_surface.MaterialOverride;
        _jetMaterial = (ShaderMaterial)_jet.MaterialOverride;
        _waterMaterial.SetShaderParameter("well_min", Well.Position);
        _waterMaterial.SetShaderParameter("well_max", Well.End);
        _surface.Hide();
        _jet.Hide();
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        _pump.Stop();
        _pump.Stream = null;
        _flowScale = 0f;
        _flowCycle = 0f;
        _surfaceLiters = 0f;
        _surfaceUp = Vector3.Up;
        RequestReady();
    }

    public override void _Process(double delta)
    {
        _flowCycle = (_flowCycle + (float)delta) % 1f;
        _jetMaterial.SetShaderParameter(CycleParameter, _flowCycle);
    }

    internal void Present(float liters, float flowLitersPerSecond, Vector3 localGravity)
    {
        if (!float.IsFinite(liters) || liters is < 0f or > BoatBilge.CapacityLiters)
            throw new ArgumentOutOfRangeException(nameof(liters));
        if (!float.IsFinite(flowLitersPerSecond) || flowLitersPerSecond is < 0f or > BoatBilge.PumpLitersPerSecond)
            throw new ArgumentOutOfRangeException(nameof(flowLitersPerSecond));
        if (!localGravity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(localGravity));
        if (!IsNodeReady()) throw new InvalidOperationException("Add the bilge view to the scene before presenting it.");
        PresentSurface(liters, localGravity);
        PresentDischarge(flowLitersPerSecond / BoatBilge.PumpLitersPerSecond);
    }

    private void PresentSurface(float liters, Vector3 gravity)
    {
        _surface.Visible = liters > 0f;
        if (liters == 0f) return;
        var absolute = gravity.Abs();
        float dominant = absolute[(int)absolute.MaxAxisIndex()];
        var up = dominant >= MinimumGravity ? -(gravity / dominant).Normalized() : _surfaceUp;
        if (liters == _surfaceLiters && up.IsEqualApprox(_surfaceUp)) return;
        _surfaceLiters = liters;
        _surfaceUp = up;
        var across = (Mathf.Abs(up.Z) < 0.9f ? Vector3.Forward : Vector3.Right).Cross(up).Normalized();
        var surface = new Basis(across, up, across.Cross(up));
        float fraction = liters * CubicMetersPerLiter / WellCapacityCubicMeters;
        float offset = SurfaceOffset(fraction, up.Abs() * Well.Size);
        _waterMaterial.SetShaderParameter(SurfaceFrameParameter, new Transform3D(surface, Well.GetCenter() + up * offset));
    }

    private void PresentDischarge(float scale)
    {
        if (scale == _flowScale) return;
        _flowScale = scale;
        bool active = scale > 0f;
        _jet.Visible = active;
        SetProcess(active);
        _jetMaterial.SetShaderParameter(FlowParameter, scale);
        if (!active)
        {
            _pump.Stop();
            return;
        }
        if (_pump.Stream == null)
        {
            using var sound = PumpLoop();
            _pump.Stream = sound;
        }
        _pump.VolumeDb = PumpVolumeDb + Mathf.LinearToDb(scale);
        if (!_pump.Playing) _pump.Play();
    }

    private static float SurfaceOffset(float fraction, Vector3 projected)
    {
        Span<double> widths = stackalloc double[3];
        int axes = 0;
        double extent = 0d, normalization = 1d;
        for (int i = 0; i < 3; i++)
        {
            if (projected[i] <= MinimumProjectedWidthMeters) continue;
            widths[axes++] = projected[i];
            extent += projected[i];
            normalization *= projected[i] * axes;
        }
        // A uniform point in the prismatic well projects to the sum of the independent axis widths.
        // Its cumulative volume is symmetric around the well center.
        double target = Math.Min(fraction, 1d - fraction) * normalization;
        double lower = 0d, upper = extent * 0.5d;
        for (int i = 0; i < SurfaceSearchSteps; i++)
        {
            double middle = (lower + upper) * 0.5d;
            if (ProjectedVolume(middle, widths[..axes]) < target) lower = middle;
            else upper = middle;
        }
        double offset = (lower + upper - extent) * 0.5d;
        return (float)(fraction > 0.5f ? -offset : offset);
    }

    private static double ProjectedVolume(double level, ReadOnlySpan<double> widths)
    {
        double volume = 0d;
        for (int mask = 0; mask < 1 << widths.Length; mask++)
        {
            double depth = level;
            int sign = 1;
            for (int i = 0; i < widths.Length; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                depth -= widths[i];
                sign = -sign;
            }
            if (depth <= 0d) continue;
            volume += sign * (widths.Length switch { 1 => depth, 2 => depth * depth, _ => depth * depth * depth });
        }
        return volume;
    }

    private static AudioStreamWav PumpLoop()
    {
        const int SampleRate = 22050;
        const float MotorHz = 92f;
        byte[] data = new byte[SampleRate * sizeof(short)];
        for (int i = 0; i < SampleRate; i++)
        {
            float phase = Mathf.Tau * i / SampleRate;
            float motor = phase * MotorHz;
            float ripple = 0.80f + 0.20f * Mathf.Sin(phase * 23f);
            float tone = ripple * (0.40f * Mathf.Sin(motor) + 0.20f * Mathf.Sin(motor * 2f)
                + 0.07f * Mathf.Sin(motor * 4f + 0.22f * Mathf.Sin(motor * 0.5f)) + 0.03f * Mathf.Sin(motor * 8f));
            short sample = (short)(short.MaxValue * tone);
            data[2 * i] = (byte)sample;
            data[2 * i + 1] = (byte)(sample >> 8);
        }
        return new AudioStreamWav
        {
            Data = data,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = SampleRate,
        };
    }
}
