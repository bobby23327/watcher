using Godot;
using System;

public partial class Ocean
{
    private const SeaSurfaceKind PhysicalSeaSurface = SeaSurfaceKind.ShortWaveDamp | SeaSurfaceKind.WhaleFootprint;
    private static readonly StringName SeaSurfaceMask = "sea_surface_mask", SeaSurfacePatches = "sea_surface_patches";
    private static readonly StringName SeaSurfaceNight = "sea_surface_night";
    private readonly Vector4[] _seaSurfacePatches = new Vector4[SeaSurfaceFrame.PayloadVectors];
    private SeaSurfaceFrame _seaSurfaceFrame;
    private SeaSurfaceKind _seaSurfaceMask;
    private float _seaSurfaceNight;

    internal void SetSeaSurfaceModulation(in SeaSurfaceFrame frame, float nightFactor)
    {
        RequireVoyage();
        if (!(nightFactor >= 0f && nightFactor <= 1f)) throw new ArgumentOutOfRangeException(nameof(nightFactor));
        if (_seaSurfaceFrame != frame) SetSeaSurfacePatches(frame);
        float night = (_seaSurfaceMask & SeaSurfaceKind.Bioluminescence) != 0 ? nightFactor : 0f;
        if (_seaSurfaceNight == night) return;
        _seaSurfaceNight = night;
        _water.SetShaderParameter(SeaSurfaceNight, night);
    }

    private void SetSeaSurfacePatches(in SeaSurfaceFrame frame)
    {
        frame.Validate();
        if (_seaSurfaceFrame.FirstDamp != frame.FirstDamp || _seaSurfaceFrame.SecondDamp != frame.SecondDamp
            || _seaSurfaceFrame.Footprint != frame.Footprint) _shoreQueryVersion++;
        _seaSurfaceFrame = frame;
        var mask = frame.Mask;
        if (mask != SeaSurfaceKind.None)
        {
            frame.Pack(_seaSurfacePatches);
            _water.SetShaderParameter(SeaSurfacePatches, _seaSurfacePatches);
        }
        if (_seaSurfaceMask == mask) return;
        _seaSurfaceMask = mask;
        _water.SetShaderParameter(SeaSurfaceMask, (int)mask);
    }

    private SeaSurfaceWaves SampleSeaSurfaceWaves(Vector2 coastXZ, float gridSpan) => (_seaSurfaceMask & PhysicalSeaSurface) != 0
        ? _seaSurfaceFrame.SampleWaves(HillChartPosition(coastXZ), gridSpan) : default;

    internal static void SyncSeaSurfaceWaves(ShaderMaterial water, ShaderMaterial destination)
    {
        int mask = water.GetShaderParameter(SeaSurfaceMask).AsInt32() & (int)PhysicalSeaSurface;
        if (mask != 0)
        {
            using var patches = water.GetShaderParameter(SeaSurfacePatches);
            destination.SetShaderParameter(SeaSurfacePatches, patches);
        }
        if (mask != destination.GetShaderParameter(SeaSurfaceMask).AsInt32())
            destination.SetShaderParameter(SeaSurfaceMask, mask);
    }
}
