using Godot;
using System;

internal sealed class CoastalSprayDraw : IDisposable
{
    private static readonly StringName UseSprayHistoryUniform = "use_spray_history";
    private static readonly StringName CoastalSprayHistoryUniform = "coastal_spray_history";
    private static readonly StringName SurgeRimParameter = "surge_rim";
    private static readonly StringName SprayFilamentsParameter = "spray_filaments";
    private static readonly StringName SprayBillowsParameter = "spray_billows";
    private static readonly StringName MistBlueNoiseParameter = "mist_blue_noise";
    private static readonly StringName SurgeBodyParameter = "surge_body";
    private static readonly StringName CrestLaceVariantsParameter = "crest_lace_variants";
    private static readonly StringName CoastalGridParameter = "coastal_grid";
    private static readonly StringName CoastalBedParameter = "coastal_bed";
    private static readonly StringName OffshoreRiseMParameter = "offshore_rise_m";
    private static readonly StringName ImpactClockParameter = "impact_clock";
    private static readonly StringName SprayWindMpsParameter = "spray_wind_mps";
    private static readonly StringName SprayActivityParameter = "spray_activity";
    private static readonly StringName CoastFromWorldParameter = "coast_from_world";
    private static readonly StringName CoastalWindFieldParameter = "coastal_wind_field";
    private static readonly StringName HasCoastalWindParameter = "has_coastal_wind";
    private const string AssetRoot = "res://world/weather/shore_impact/";
    private const int AfterSeaPriority = 2;
    private const int SurgeForms = 8, FramesPerSurge = 48, FramePixels = 192;
    private static readonly StringName TallSprayShapes = "tall_spray_shapes";
    private static readonly StringName CliffSpumeVolume = "cliff_spume_volume";
    private static readonly StringName SkyFill = "coastal_sky_fill";
    private static readonly StringName MistLightDirection = "spray_mist_light_direction";
    private static readonly StringName NativeObserver = "native_crest_observer";
    private static readonly Aabb FlightBounds = new(new Vector3(-192, -12, -192), new Vector3(384, 94, 384));
    private static readonly StringName[] SurfaceInputs =
        ["u_TideLevel", "orbital_steepness", "particle_wave_field", "particle_wave_times", "particle_wave_gain",
            "shore_backwash", "shore_backwash_grid", "shore_backwash_blend",
            FftSurfaceResolve.Field, FftSurfaceResolve.Blend,
            "voyage_grid_center", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings"];
    private readonly Surf _owner;
    private readonly Ocean _sea;
    private readonly ShaderMaterial _spray;
    private ShaderMaterial _offscreen, _mistContact;
    private ulong _spraySurfaceRevision, _offscreenSurfaceRevision, _mistSurfaceRevision;
    private Vector4 _bedMapping;
    private readonly CoastalSprayDrawIndirect _indirect;
    private readonly CoastalSprayDrawFixed _fixed;
    private readonly CoastalSurgeCrests _crests;
    private readonly CoastalImpactDroplets _droplets;
    private readonly Mesh _cutout;
    private Transform3D _coast;
    private Texture2D _bed;
    private float _seaRise = float.NaN;
    private bool _froxelMist, _hasFrame;
    private float _clock, _activity, _tide;
    private CoastalSprayEnvelope _envelope;
    private Vector4 _nativeObserver;
    private RockWaterlineField _rock;
    internal bool DrawsEllipsoidMist => !_froxelMist && _activity > 0 && _crests.HasRocks;

    public CoastalSprayDraw(Surf owner, Texture2Drd history)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _sea = owner.GetParent() as Ocean;
        ArgumentNullException.ThrowIfNull(history);
        _spray = LoadSpray();
        bool fixedSubmission = RenderingServer.GetCurrentRenderingDriverName().Equals("d3d12", StringComparison.OrdinalIgnoreCase);
        _cutout = Cutout(fixedSubmission);
        _spray.SetShaderParameter(UseSprayHistoryUniform, true);
        _spray.SetShaderParameter(CoastalSprayHistoryUniform, history);
        // D3D12 4.7.2 can lose its device when Forward+ submits an indexed indirect MultiMesh.
        if (!fixedSubmission)
            _indirect = new CoastalSprayDrawIndirect(history, owner, _cutout, FlightBounds);
        else _fixed = new CoastalSprayDrawFixed(owner, _cutout, FlightBounds);
        owner.CustomAabb = FlightBounds;
        owner.MaterialOverride = _spray;
        _crests = new CoastalSurgeCrests(owner, _spray, history, fixedSubmission);
        _droplets = new CoastalImpactDroplets(owner, history, _crests.Selection);
    }

    private static ShaderMaterial LoadSpray()
    {
        var shader = ResourceLoader.Load<Shader>(AssetRoot + "coastal_spray.gdshader")
            ?? throw new InvalidOperationException("The coastal spray shader is missing.");
        var material = new ShaderMaterial { Shader = shader, RenderPriority = AfterSeaPriority };
        BindFlipbook(material, "spray_", "flip_", new(16, 12));
        BindFlipbook(material, "surge_", "surge_", new(32, 12));
        var rim = ResourceLoader.Load<Texture2D>(AssetRoot + "art/surge_rim.png")
            ?? throw new InvalidOperationException("The coastal surge cutouts and launch rims are missing.");
        if (rim.GetSize() != new Vector2I(16, SurgeForms * FramesPerSurge))
            throw new InvalidOperationException($"Unexpected coastal surge rim size {rim.GetSize()}.");
        material.SetShaderParameter(SurgeRimParameter, rim);
        BindWaterBody(material);
        var filaments = ResourceLoader.Load<Texture2D>(AssetRoot + "art/spray_filaments.png")
            ?? throw new InvalidOperationException("The coastal spray filament field is missing.");
        var billows = ResourceLoader.Load<Texture3D>("res://world/weather/cloud_billows.res")
            ?? throw new InvalidOperationException("The coastal spray billow field is missing.");
        material.SetShaderParameter(SprayFilamentsParameter, filaments);
        material.SetShaderParameter(SprayBillowsParameter, billows);
        material.SetShaderParameter(MistBlueNoiseParameter, GD.Load<Texture2D>("res://world/weather/cloud_rendering/cloud_blue_noise.png")
            ?? throw new InvalidOperationException("The coastal mist sampling sequence is missing."));
        return material;
    }

    private static void BindFlipbook(ShaderMaterial material, string uniformPrefix, string assetPrefix, Vector2I tiles)
    {
        foreach (string channel in new[] { "density", "flow", "normal", "light_positive", "light_negative" })
        {
            string path = AssetRoot + "art/" + assetPrefix + channel + ".png";
            var texture = ResourceLoader.Load<Texture2D>(path) ?? throw new InvalidOperationException($"Missing impact atlas {path}.");
            Vector2I expected = tiles * (channel == "normal" ? FramePixels / 2 : FramePixels);
            if (texture.GetSize() != expected)
                throw new InvalidOperationException($"Impact atlas {path} must be {expected}, got {texture.GetSize()}.");
            material.SetShaderParameter(uniformPrefix + channel, texture);
        }
    }

    private static void BindWaterBody(ShaderMaterial material)
    {
        var atlas = GD.Load<Texture2D>(AssetRoot + "art/surge_body.png")
            ?? throw new InvalidOperationException("Missing reconstructed coastal water surfaces.");
        if (atlas.GetWidth() != 2 * CoastalSurgeCrests.BodyVertices || atlas.GetHeight() != SurgeForms * FramesPerSurge)
            throw new InvalidOperationException($"Unexpected coastal water surface atlas size {atlas.GetSize()}.");
        material.SetShaderParameter(SurgeBodyParameter, atlas);
        var lace = GD.Load<CompressedTexture2DArray>(AssetRoot + "art/crest_lace_variants.png")
            ?? throw new InvalidOperationException("Missing translucent crest spray textures.");
        if (lace.GetLayers() < 12) throw new InvalidOperationException("The coastal lip, jet and fan palettes require twelve spray shapes.");
        material.SetShaderParameter(CrestLaceVariantsParameter, lace);
        BindSprayLayers(material, lace);
    }

    private static void BindSprayLayers(ShaderMaterial material, TextureLayered reference)
    {
        var laceSize = new Vector2I(reference.GetWidth(), reference.GetHeight());
        BindLayeredTexture(material, TallSprayShapes, "tall_spray_shapes.png", laceSize, 8);
        BindLayeredTexture(material, CliffSpumeVolume, "cliff_spume.png", new(256, 256), 60);
    }

    private static void BindLayeredTexture(ShaderMaterial material, StringName input, string file, Vector2I size, int layers)
    {
        var texture = ResourceLoader.Load<CompressedTexture2DArray>(AssetRoot + "art/" + file)
            ?? throw new InvalidOperationException($"Missing coastal spray array {file}.");
        if (texture.GetWidth() != size.X || texture.GetHeight() != size.Y || texture.GetLayers() != layers || !texture.HasMipmaps())
            throw new InvalidOperationException($"Expected {layers} mipmapped {size} layers in {file}, got {texture.GetLayers()} x {texture.GetWidth()}x{texture.GetHeight()}.");
        foreach (var uniform in material.Shader.GetShaderUniformList())
        {
            if (uniform.AsGodotDictionary()["name"].AsStringName() != input) continue;
            material.SetShaderParameter(input, texture);
            return;
        }
        throw new InvalidOperationException($"Missing {input} in {material.Shader.ResourcePath}.");
    }

    private static ArrayMesh Cutout(bool compact)
    {
        // Padded union of all visible FLIP frames; opposite walls and glancing splashes occupy different corners.
        Vector2[] outline = [new(0.0817f, 0.2306f), new(0.9548f, 0.2306f), new(0.9985f, 0.2744f), new(0.9985f, 0.9704f),
            new(0.9689f, 1), new(0.0259f, 1), new(0.0015f, 0.9756f), new(0.0015f, 0.3108f)];
        Vector2[] round = [new(0.29f, 0), new(0.71f, 0), new(1, 0.29f), new(1, 0.71f),
            new(0.71f, 1), new(0.29f, 1), new(0, 0.71f), new(0, 0.29f)];
        var columnUv = SubdivideOutline(outline, new Vector2(0.5f, 0.67f));
        var roundUv = SubdivideOutline(round, Vector2.One * 0.5f);
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Array.ConvertAll(columnUv, uv => new Vector3(uv.X - 0.5f, 1 - uv.Y, 0));
        arrays[(int)Mesh.ArrayType.TexUV] = columnUv;
        arrays[(int)Mesh.ArrayType.TexUV2] = roundUv;
        arrays[(int)Mesh.ArrayType.Index] = compact ? CompactSheetTriangles(outline.Length) : SheetTriangles(outline.Length);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static Vector2[] SubdivideOutline(Vector2[] rim, Vector2 center)
    {
        // One interior ring lets the falling sheet bow away from the rock across its width.
        const float innerRing = 0.54f;
        var uv = new Vector2[1 + 2 * rim.Length];
        uv[0] = center;
        for (int i = 0; i < rim.Length; i++)
        {
            uv[1 + i] = center.Lerp(rim[i], innerRing);
            uv[1 + i + rim.Length] = rim[i];
        }
        return uv;
    }

    private static int[] SheetTriangles(int spokes)
    {
        var indices = new int[9 * spokes];
        for (int i = 0; i < spokes; i++)
        {
            int a = 1 + i, b = 1 + (i + 1) % spokes, k = i * 9;
            indices[k] = 0; indices[k + 1] = a; indices[k + 2] = b;
            indices[k + 3] = a; indices[k + 4] = a + spokes; indices[k + 5] = b + spokes;
            indices[k + 6] = a; indices[k + 7] = b + spokes; indices[k + 8] = b;
        }
        return indices;
    }

    private static int[] CompactSheetTriangles(int spokes)
    {
        // Keep the original rim and the two inside vertices that control the crown and wet foot.
        const int upperControl = 1, lowerControl = 5;
        var indices = new System.Collections.Generic.List<int>(36);
        int rimStart = 1 + spokes;
        for (int i = 0; i < spokes; i++)
        {
            int j = (i + 1) % spokes;
            int a = rimStart + i, b = rimStart + j;
            if (i is upperControl or lowerControl) indices.AddRange([0, i + 1, b, i + 1, a, b]);
            else if (j is upperControl or lowerControl) indices.AddRange([0, a, j + 1, j + 1, a, b]);
            else indices.AddRange([0, a, b]);
        }
        return indices.ToArray();
    }

    internal ShaderMaterial BindOffscreen()
    {
        if (_offscreen != null) return _offscreen;
        _offscreen = new ShaderMaterial { RenderPriority = AfterSeaPriority,
            Shader = GD.Load<Shader>(AssetRoot + "coastal_spray_half.gdshader")
                ?? throw new InvalidOperationException("The half-resolution coastal spray shader is missing.") };
        BindSprayLayers(_offscreen, _spray.GetShaderParameter(CrestLaceVariantsParameter).As<TextureLayered>());
        return _offscreen;
    }

    internal void CopyOffscreenInputs()
    {
        OceanShaderParameters.For(_offscreen).Invalidate();
        _offscreenSurfaceRevision = 0;
        foreach (var input in _offscreen.Shader.GetShaderUniformList())
        {
            StringName name = input.AsGodotDictionary()["name"].AsStringName();
            using var value = _spray.GetShaderParameter(name);
            _offscreen.SetShaderParameter(name, value);
        }
    }

    private void SetInput<[MustBeVariant] T>(StringName name, T value)
    {
        OceanShaderParameters.For(_spray).Set(name, value);
        if (_owner.Resolution == Surf.SprayResolution.Half && _offscreen != null)
            OceanShaderParameters.For(_offscreen).Set(name, value);
    }

    private void SetContact<[MustBeVariant] T>(StringName name, T value)
    {
        SetInput(name, value);
        if (_mistContact != null) OceanShaderParameters.For(_mistContact).Set(name, value);
    }

    internal void AttachMistContact(ShaderMaterial material)
    {
        _mistContact = material ?? throw new ArgumentNullException(nameof(material));
        _mistSurfaceRevision = 0;
        if (_bed != null)
        {
            var parameters = OceanShaderParameters.For(material);
            parameters.Set(CoastalBedParameter, _bed);
            parameters.Set(CoastalGridParameter, _bedMapping);
            parameters.Set(OffshoreRiseMParameter, _seaRise);
        }
        _rock?.Bind(material);
    }

    internal void UseFroxelMist(bool enabled, CoastalImpactCell[] cells)
    {
        if (_froxelMist == enabled) return;
        _froxelMist = enabled;
        _fixed?.Rebuild(cells, includeMist: !enabled);
    }

    public void Rebuild(CoastalImpactCell[] cells)
    {
        _crests.Rebuild(cells);
        if (_indirect != null) _indirect.Rebuild(cells);
        else _fixed.Rebuild(cells, includeMist: !_froxelMist);
    }

    public void Advance(float clock, Vector2 windMps, float activity, float tide, CoastalSprayEnvelope? envelope = null)
    {
        if (!float.IsFinite(clock) || !windMps.IsFinite() || !(activity >= 0 && activity <= 1))
            throw new ArgumentOutOfRangeException(nameof(clock), "Invalid coastal spray forcing.");
        _droplets.Advance(clock, windMps, tide);
        SetContact(ImpactClockParameter, clock);
        SetInput(SprayWindMpsParameter, windMps);
        SetInput(SprayActivityParameter, activity);
        var coast = _owner.GlobalTransform;
        if (coast != _coast)
        {
            SetInput(CoastFromWorldParameter, coast.AffineInverse());
            _coast = coast;
        }
        (_clock, _activity, _tide) = (clock, activity, tide);
        _envelope = envelope ?? new(float.PositiveInfinity, 0, 0, 0);
        _hasFrame = true;
    }

    internal void PrepareView(double displaySeconds)
    {
        if (!_hasFrame) return;
        if (!_owner.IsVisibleInTree())
        {
            _crests.Suspend();
            _droplets.PrepareView(default, 0, _owner.Layers);
            return;
        }
        var observer = _owner.GetViewport().GetCamera3D();
        // Camera movement and resolution changes also apply when a photograph freezes the wave clock.
        var world = observer == null ? _owner.ToGlobal(FlightBounds.End + Vector3.Up * 100) : observer.GetCameraTransform().Origin;
        var eye = _owner.ToLocal(world);
        var native = observer != null ? new Vector4(world.X, world.Y, world.Z, 1) : Vector4.Zero;
        if (_nativeObserver != native)
        {
            _nativeObserver = native;
            SetInput(NativeObserver, native);
        }
        _indirect?.Advance(_clock, _activity, eye, includeMist: !_froxelMist, _tide);
        _fixed?.Prepare(_activity, _envelope);
        _crests.Advance(_clock, observer == null ? 0 : _activity, eye, _tide, _owner.Layers, displaySeconds);
        _droplets.PrepareView(eye, _crests.Visible ? _activity : 0, _owner.Layers);
    }

    public void SetWindField(Texture2D coastWind)
    {
        ArgumentNullException.ThrowIfNull(coastWind);
        _droplets.SetWindField(coastWind);
        SetInput(CoastalWindFieldParameter, coastWind);
        SetInput(HasCoastalWindParameter, true);
    }

    internal void BindSurface(FftSea waves, CoastalBathymetry bed, ShaderMaterial water, float rise)
    {
        waves.BindTo(_spray);
        if (_owner.Resolution == Surf.SprayResolution.Half) waves.BindTo(_offscreen);
        if (_froxelMist) waves.BindTo(_mistContact);
        BindSurfaceInputs(water);
        if (_bed != bed.Texture)
        {
            _bed = bed.Texture;
            SetContact(CoastalBedParameter, _bed);
            _bedMapping = bed.GridMapping;
            SetContact(CoastalGridParameter, _bedMapping);
        }
        if (_seaRise == rise) return;
        _seaRise = rise;
        SetContact(OffshoreRiseMParameter, rise);
    }

    private void BindSurfaceInputs(ShaderMaterial water)
    {
        var source = _sea?.WaterParameters;
        if (source?.Owns(water) == true)
        {
            source.CopyTo(OceanShaderParameters.For(_spray), SurfaceInputs, ref _spraySurfaceRevision);
            if (_owner.Resolution == Surf.SprayResolution.Half && _offscreen != null)
                source.CopyTo(OceanShaderParameters.For(_offscreen), SurfaceInputs, ref _offscreenSurfaceRevision);
            if (_mistContact != null)
                source.CopyTo(OceanShaderParameters.For(_mistContact), SurfaceInputs, ref _mistSurfaceRevision);
            return;
        }
        foreach (var input in SurfaceInputs)
        {
            using var value = water.GetShaderParameter(input);
            OceanShaderParameters.For(_spray).SetVariant(input, value);
            if (_owner.Resolution == Surf.SprayResolution.Half && _offscreen != null)
                OceanShaderParameters.For(_offscreen).SetVariant(input, value);
            if (_mistContact != null) OceanShaderParameters.For(_mistContact).SetVariant(input, value);
        }
    }

    internal void BindRockWaterlines(RockWaterlineField rock)
    {
        _rock = rock;
        rock.Bind(_spray);
        if (_offscreen != null) rock.Bind(_offscreen);
        if (_mistContact != null) rock.Bind(_mistContact);
    }

    public void SetLighting(Vector3 skyFill, Vector3 mistLightDirection)
    {
        SetInput(SkyFill, skyFill);
        SetInput(MistLightDirection, mistLightDirection);
    }

    public void Dispose()
    {
        _droplets.Dispose();
        _crests.Dispose();
        _indirect?.Dispose();
        _fixed?.Dispose();
    }
}
