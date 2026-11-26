using Godot;
using System;

internal sealed class CoastalSprayDraw : IDisposable
{
    private const string AssetRoot = "res://world/weather/shore_impact/";
    private const int AfterSeaPriority = 2;
    private static readonly Aabb FlightBounds = new(new Vector3(-168, -10, -168), new Vector3(336, 92, 336));
    private readonly Surf _owner;
    private readonly ShaderMaterial _spray;
    private ShaderMaterial _offscreen;
    private readonly CoastalSprayDrawIndirect _indirect;
    private readonly Mesh _cutout;
    private Transform3D _coast;
    private Texture2D _bed;
    private float _seaRise = float.NaN;

    public CoastalSprayDraw(Surf owner, Texture2D events)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        ArgumentNullException.ThrowIfNull(events);
        _spray = LoadSpray();
        _cutout = Cutout();
        // D3D12 4.7.2 can lose its device when Forward+ submits an indexed indirect MultiMesh.
        if (RenderingServer.GetCurrentRenderingDriverName().Equals("d3d12", StringComparison.OrdinalIgnoreCase))
        {
            _spray.SetShaderParameter("fixed_coastal_cells", true);
            _spray.SetShaderParameter("coastal_events", events);
        }
        else _indirect = new CoastalSprayDrawIndirect(events, owner, _cutout, FlightBounds);
        owner.CustomAabb = FlightBounds;
        owner.MaterialOverride = _spray;
    }

    private static ShaderMaterial LoadSpray()
    {
        var shader = ResourceLoader.Load<Shader>(AssetRoot + "coastal_spray.gdshader")
            ?? throw new InvalidOperationException("The coastal spray shader is missing.");
        var material = new ShaderMaterial { Shader = shader, RenderPriority = AfterSeaPriority };
        foreach (string prefix in new[] { "spray_", "surge_" })
        foreach (string channel in new[] { "density", "flow", "normal", "light_positive", "light_negative" })
        {
            string atlas = prefix + channel;
            var image = ResourceLoader.Load<Texture2D>(AssetRoot + "art/" + atlas + ".png");
            if (image == null) throw new InvalidOperationException($"Missing impact spray atlas {atlas}.");
            material.SetShaderParameter(atlas, image);
        }
        return material;
    }

    private static ArrayMesh Cutout()
    {
        // Union of the four baked silhouettes, including their interpolated landing wings.
        Vector2[] outline = [new(0.244f, 0.359f), new(0.761f, 0.377f), new(0.842f, 0.518f), new(0.991f, 0.951f),
            new(0.963f, 1), new(0, 1), new(0, 0.846f), new(0.118f, 0.485f)];
        Vector2[] round = [new(0.29f, 0), new(0.71f, 0), new(1, 0.29f), new(1, 0.71f),
            new(0.71f, 1), new(0.29f, 1), new(0, 0.71f), new(0, 0.29f)];
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Array.ConvertAll(outline, uv => new Vector3(uv.X - 0.5f, 1 - uv.Y, 0));
        arrays[(int)Mesh.ArrayType.TexUV] = outline;
        arrays[(int)Mesh.ArrayType.TexUV2] = round;
        arrays[(int)Mesh.ArrayType.Index] = new int[] { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 6, 0, 6, 7 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    internal ShaderMaterial BindOffscreen()
    {
        if (_offscreen != null) return _offscreen;
        _offscreen = new ShaderMaterial { RenderPriority = AfterSeaPriority,
            Shader = GD.Load<Shader>(AssetRoot + "coastal_spray_half.gdshader")
                ?? throw new InvalidOperationException("The half-resolution coastal spray shader is missing.") };
        return _offscreen;
    }

    internal void CopyOffscreenInputs()
    {
        foreach (var input in _offscreen.Shader.GetShaderUniformList())
        {
            StringName name = input.AsGodotDictionary()["name"].AsStringName();
            _offscreen.SetShaderParameter(name, _spray.GetShaderParameter(name));
        }
    }

    private void SetInput(StringName name, Variant value)
    {
        _spray.SetShaderParameter(name, value);
        if (_owner.Resolution == Surf.SprayResolution.Half)
            _offscreen?.SetShaderParameter(name, value);
    }

    public void Rebuild(CoastalImpactCell[] cells)
    {
        if (_indirect != null) _indirect.Rebuild(cells);
        else _owner.Multimesh = CoastalSprayDrawCells.Build(cells, _cutout, FlightBounds);
    }

    public void Advance(float clock, Vector2 windMps, float activity, float swellRmsM)
    {
        if (!float.IsFinite(clock) || !windMps.IsFinite() || !(activity >= 0 && activity <= 1))
            throw new ArgumentOutOfRangeException(nameof(clock), "Invalid coastal spray forcing.");
        if (!float.IsFinite(swellRmsM) || swellRmsM < 0) throw new ArgumentOutOfRangeException(nameof(swellRmsM));
        SetInput("impact_clock", clock);
        SetInput("spray_wind_mps", windMps);
        SetInput("spray_activity", activity);
        SetInput("surge_swell_rms_m", swellRmsM);
        var coast = _owner.GlobalTransform;
        if (coast != _coast)
        {
            SetInput("coast_from_world", coast.AffineInverse());
            _coast = coast;
        }
        if (_indirect == null) return;
        var observer = _owner.GetViewport().GetCamera3D();
        // Editor previews without an observer retain the main sheet and omit close-up detail.
        var eye = observer == null ? new Vector3(0, FlightBounds.End.Y + 100, 0) : _owner.ToLocal(observer.GlobalPosition);
        _indirect.Advance(clock, activity, swellRmsM, eye);
    }

    public void SetWindField(Texture2D coastWind)
    {
        ArgumentNullException.ThrowIfNull(coastWind);
        SetInput("coastal_wind_field", coastWind);
        SetInput("has_coastal_wind", true);
    }

    internal void BindMistWaterline(FftSea waves, CoastalBathymetry bed, float rise)
    {
        waves.BindTo(_spray);
        if (_owner.Resolution == Surf.SprayResolution.Half) waves.BindTo(_offscreen);
        if (_bed != bed.Texture)
        {
            _bed = bed.Texture;
            SetInput("coastal_bed", _bed);
            SetInput("coastal_grid", bed.GridMapping);
        }
        if (_seaRise == rise) return;
        _seaRise = rise;
        SetInput("offshore_rise_m", rise);
    }

    public void SetSkyFill(Vector3 skyFill) => SetInput("coastal_sky_fill", skyFill);

    public void Dispose() => _indirect?.Dispose();
}
