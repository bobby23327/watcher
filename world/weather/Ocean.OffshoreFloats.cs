using Godot;
using System;
using System.Collections.Generic;

public partial class Ocean
{
    private static readonly StringName FloatCoast = "offshore_float_coast_from_world", FloatLevelClock = "offshore_float_level_clock";
    private readonly List<ShaderMaterial> _offshoreFloatMaterials = [];

    internal float SampleOffshoreLongHeight(Vector2 engineXZ)
    {
        RequireVoyage();
        if (!engineXZ.IsFinite()) throw new ArgumentOutOfRangeException(nameof(engineXZ));
        var source = ToCoastXZ(engineXZ);
        var hill = SampleHillField(source);
        float level = _pose.Origin.Y + TideLevel + hill.X;
        if (HillMacroOnly) return level;
        var swell = _oceanFft.SampleDisplacement(source, 0f, 1f, Vector3.One);
        return level + (HillSurfaceActive ? CoupleWaveToHill(swell, hill, HillControlAt(source)).Y : swell.Y);
    }

    internal void BindOffshoreFloatMaterial(ShaderMaterial material)
    {
        RequireVoyage();
        ArgumentNullException.ThrowIfNull(material);
        if (_offshoreFloatMaterials.Contains(material)) return;
        RefreshFrame();
        _offshoreFloatMaterials.Add(material);
        BindHillMaterial(material);
        BindOffshoreFloatFrame(material);
        UpdateOffshoreFloatMaterial(material);
    }

    private void RefreshOffshoreFloatFrame()
    {
        foreach (var material in _offshoreFloatMaterials)
            if (IsInstanceValid(material)) BindOffshoreFloatFrame(material);
    }

    private void BindOffshoreFloatFrame(ShaderMaterial material) =>
        material.SetShaderParameter(FloatCoast, _pose.AffineInverse());

    private void UpdateOffshoreFloatMaterials()
    {
        for (int i = _offshoreFloatMaterials.Count - 1; i >= 0; i--)
        {
            var material = _offshoreFloatMaterials[i];
            if (!IsInstanceValid(material)) { _offshoreFloatMaterials.RemoveAt(i); continue; }
            UpdateOffshoreFloatMaterial(material);
        }
    }

    private void UpdateOffshoreFloatMaterial(ShaderMaterial material)
    {
        _oceanFft.BindLongSurface(material);
        material.SetShaderParameter(FloatLevelClock, new Vector2(_pose.Origin.Y + TideLevel, _waveClock));
    }
}
