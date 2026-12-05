#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal readonly record struct IslandHlodSample(Vector3 Point, Vector3 Normal, Vector2 Uv, Vector2 Uv2, Color Color);

internal readonly record struct IslandHlodPigment(Vector2 Finish, Func<IslandHlodSample, Color> Sample);

internal sealed class IslandHlodPigments : IDisposable
{
    private const int PigmentMapSide = 32;
    private const string Legacy = "res://world/voyage/legacy_watch/materials/";
    private readonly Dictionary<Texture2D, Image> _images = [];

    internal IslandHlodPigment Read(IslandHlodSurface source) => source.Material switch
    {
        BaseMaterial3D standard => FromStandard(standard),
        ShaderMaterial shader => FromShader(shader, source.Name),
        _ => throw new InvalidDataException($"Missing or unsupported exterior material on {source.Name}."),
    };

    private IslandHlodPigment FromStandard(BaseMaterial3D material)
    {
        var tint = material.AlbedoColor.SrgbToLinear();
        var texture = material.AlbedoTexture == null ? null : PigmentImage(material.AlbedoTexture);
        var scale = new Vector2(material.Uv1Scale.X, material.Uv1Scale.Y);
        var offset = new Vector2(material.Uv1Offset.X, material.Uv1Offset.Y);
        return new(new(material.Roughness, material.Metallic), vertex =>
        {
            var sampled = texture == null ? Colors.White : SampleImage(texture, vertex.Uv * scale + offset, material.TextureRepeat);
            var color = !material.VertexColorUseAsAlbedo ? Colors.White : material.VertexColorIsSrgb
                ? vertex.Color.SrgbToLinear() : vertex.Color;
            return tint * sampled * color;
        });
    }

    private IslandHlodPigment FromShader(ShaderMaterial material, string source) => material.Shader.ResourcePath switch
    {
        "res://world/island/window_station/limestone.gdshader" => Limestone(material),
        "res://world/lighting/skylight/vertex_pigment.gdshader" => VertexTint(0.84f),
        "res://world/lighthouse/plaster.gdshader" => Solid(new Color(0.74f, 0.73f, 0.66f).SrgbToLinear() * 0.82f, 0.76f),
        "res://world/lighthouse/patina.gdshader" => LighthouseFinish(material),
        "res://world/materials/painted_finish.gdshader" => PaintedFinish(material),
        Legacy + "basalt.gdshader" => new(new(0.86f, 0.03f), Basalt),
        Legacy + "masonry.gdshader" => VertexTint(0.78f, 0.82f),
        Legacy + "debris.gdshader" => VertexTint(0.73f, 0.99f),
        "res://world/ecology/reef.gdshader" => new(new(0.85f, 0f), vertex => vertex.Color),
        "res://world/island/woodland/turf.gdshader" => new(new(0.92f, 0f), Turf),
        "res://world/island/rope_bridge/plank.gdshader" => new(new(0.74f, 0f), BridgeTimber),
        "res://world/voyage/island/jetty_timber.gdshader" => JettyTimber(material),
        "res://world/voyage/island/jetty_pile.gdshader" => JettyPile(material),
        "res://world/voyage/shoal_kit/materials/shoal_sand.gdshader" => ShoalSand(material),
        "res://world/voyage/shoal_kit/materials/shoal_driftwood.gdshader" => ShoalDriftwood(material),
        "res://world/voyage/shoal_kit/materials/shoal_buoy_wreck.gdshader" => ShoalBuoyWreck(material),
        "res://world/voyage/shoal_kit/materials/shoal_rope_timber.gdshader" => ShoalRopeTimber(material),
        _ => throw new InvalidDataException($"Map material {material.Shader.ResourcePath} on {source} to an exterior pigment."),
    };

    private static IslandHlodPigment Limestone(ShaderMaterial material)
    {
        var limestone = UniformColor(material, "weathered_limestone");
        var beds = UniformColor(material, "pale_beds");
        var marl = UniformColor(material, "marl");
        var turf = UniformColor(material, "ledge_turf");
        var weathered = marl.Lerp(limestone, 0.82f);
        return new(new(0.89f, 0f), vertex =>
        {
            var point = vertex.Point;
            var bedding = 0.5f + 0.5f * Mathf.Sin(0.26f * point.X + 0.43f * point.Y - 0.19f * point.Z);
            float grasses = Mathf.SmoothStep(0.60f, 0.94f, vertex.Normal.Y) * Mathf.SmoothStep(4f, 12f, point.Y);
            float tide = Mathf.SmoothStep(0.5f, 3.7f, point.Y);
            var stone = weathered.Lerp(beds, 0.25f * bedding);
            return stone.Lerp(turf, 0.64f * grasses) * Mathf.Lerp(0.62f, 1f, tide);
        });
    }

    private static IslandHlodPigment LighthouseFinish(ShaderMaterial material)
    {
        const float AverageNoise = 0.5f;
        var pigment = UniformColor(material, "pigment");
        var deposit = UniformColor(material, "deposit");
        float metal = UniformFactor(material, "metalness");
        float stain = Mathf.SmoothStep(0.37f, 0.64f, AverageNoise) * UniformFactor(material, "pitting");
        var albedo = (pigment * (0.70f + 0.48f * AverageNoise)).Lerp(deposit, stain);
        float roughness = Mathf.Lerp(Mathf.Lerp(0.68f, 0.25f, metal), 0.88f, stain);
        return new(new(roughness, Mathf.Lerp(metal, 0.02f, stain)), vertex => albedo * vertex.Color);
    }

    private IslandHlodPigment PaintedFinish(ShaderMaterial material)
    {
        var pigment = ReadShaderImage(material, "pigment_map");
        var finish = new Vector2(UniformFactor(material, "rough_factor"), UniformFactor(material, "metal_factor"));
        return new(finish, vertex => SampleImage(pigment, vertex.Uv, true));
    }

    private static Color UniformColor(ShaderMaterial material, StringName name)
    {
        using var value = material.GetShaderParameter(name);
        if (value.VariantType != Variant.Type.Color)
            throw new InvalidDataException($"Missing HLOD pigment {name} on {material.ResourcePath}.");
        return value.AsColor().SrgbToLinear();
    }

    private static float UniformFactor(ShaderMaterial material, StringName name)
    {
        using var value = material.GetShaderParameter(name);
        float factor = value.AsSingle();
        if (value.VariantType != Variant.Type.Float || !float.IsFinite(factor) || factor < 0f || factor > 1f)
            throw new InvalidDataException($"Expected HLOD material factor {name} in [0, 1] for {material.ResourceName}.");
        return factor;
    }

    private static Color Basalt(IslandHlodSample vertex)
    {
        var wet = new Color(0.008f, 0.016f, 0.021f);
        var dry = new Color(0.071f, 0.091f, 0.104f);
        var lichen = new Color(0.167f, 0.170f, 0.101f);
        float upland = Mathf.SmoothStep(6.5f, 17.8f, vertex.Point.Y);
        float cap = Mathf.SmoothStep(0.63f, 0.91f, vertex.Normal.Y);
        return wet.Lerp(dry, upland).Lerp(lichen, 0.30f * cap * upland) * (0.80f + vertex.Color.R * 0.28f);
    }

    private static Color Turf(IslandHlodSample vertex)
    {
        var peat = new Color(0.054f, 0.041f, 0.024f).Lerp(new Color(0.17f, 0.13f, 0.074f), 0.5f);
        var green = new Color(0.067f, 0.099f, 0.042f).Lerp(new Color(0.212f, 0.263f, 0.097f), 0.5f);
        var straw = new Color(0.17f, 0.12f, 0.059f).Lerp(new Color(0.42f, 0.33f, 0.16f), 0.5f);
        float cover = Mathf.Clamp(vertex.Uv2.X, 0f, 1f);
        var exposure = Colors.White.Lerp(new Color(1.17f, 0.89f, 0.75f), Mathf.Clamp(vertex.Uv2.Y, 0f, 1f));
        return peat.Lerp(green * exposure, cover * 0.64f).Lerp(straw, Mathf.Lerp(0.14f, 0.38f, cover));
    }

    private static Color BridgeTimber(IslandHlodSample vertex)
    {
        var heartwood = new Color(0.24f, 0.185f, 0.12f).SrgbToLinear();
        var salt = new Color(0.63f, 0.59f, 0.50f).SrgbToLinear();
        float bleaching = 0.31f + vertex.Color.G * 0.49f;
        return heartwood.Lerp(salt, bleaching);
    }

    private IslandHlodPigment JettyTimber(ShaderMaterial material)
    {
        var wood = ReadShaderImage(material, "sawn_wood");
        var cedar = new Color(0.23f, 0.158f, 0.104f);
        var salt = new Color(0.354f, 0.346f, 0.306f);
        return new(new(0.88f, 0f), vertex =>
        {
            float board = Mathf.PosMod(Mathf.Floor(vertex.Uv.Y), 251f);
            float seed = Mathf.PosMod(Mathf.Sin(board * 17.137f + 1.771f) * 4153.723f, 1f);
            var grain = new Vector2(vertex.Uv.X * 0.53f + seed, (Mathf.PosMod(vertex.Uv.Y, 1f) - 0.5f) * 0.46f + seed * 2.7f);
            return cedar.Lerp(salt, seed * 0.71f) * (Colors.White * 0.61f + SampleImage(wood, grain, true) * 2.4f);
        });
    }

    private IslandHlodPigment JettyPile(ShaderMaterial material)
    {
        var wood = ReadShaderImage(material, "tarred_wood");
        var tar = new Color(0.088f, 0.070f, 0.050f);
        var immersed = new Color(0.041f, 0.050f, 0.034f);
        var grain = new Color(0.26f, 0.196f, 0.135f);
        return new(new(0.83f, 0f), vertex =>
        {
            Color sampled = SampleImage(wood, vertex.Uv * new Vector2(0.82f, 0.47f), true);
            float tide = 1f - Mathf.SmoothStep(-0.12f, 0.23f, vertex.Point.Y - 1.4f * sampled.R);
            float cut = Mathf.SmoothStep(0.81f, 0.97f, vertex.Normal.Y);
            return (tar + sampled * 0.8f).Lerp(immersed + sampled * 0.28f, tide).Lerp(grain, cut);
        });
    }

    private static IslandHlodPigment ShoalSand(ShaderMaterial material)
    {
        var dry = new Color(0.805f, 0.794f, 0.752f).SrgbToLinear();
        var damp = new Color(0.585f, 0.588f, 0.572f).SrgbToLinear();
        var wet = new Color(0.435f, 0.462f, 0.474f).SrgbToLinear();
        var silt = new Color(0.365f, 0.435f, 0.428f).SrgbToLinear();
        var rockDark = new Color(0.345f, 0.376f, 0.392f).SrgbToLinear();
        var rockPale = new Color(0.595f, 0.608f, 0.585f).SrgbToLinear();
        var turf = new Color(0.395f, 0.455f, 0.305f).SrgbToLinear();
        var straw = new Color(0.530f, 0.495f, 0.355f).SrgbToLinear();
        var wrack = new Color(0.225f, 0.215f, 0.160f).SrgbToLinear();
        var duneCover = turf.Lerp(straw, 0.32f);
        return new(new(0.84f, 0f), vertex =>
        {
            float y = vertex.Point.Y;
            float submerged = 1f - Mathf.SmoothStep(-0.55f, -0.02f, y);
            float wetMix = 1f - Mathf.SmoothStep(-0.04f, 0.28f, y);
            float dampMix = 1f - Mathf.SmoothStep(0.22f, 0.90f, y);
            var sand = dry.Lerp(damp, dampMix * 0.85f).Lerp(wet, wetMix).Lerp(silt, submerged);
            float rock = Mathf.Clamp(vertex.Color.R, 0f, 1f);
            float upland = Mathf.Clamp(vertex.Color.G, 0f, 1f) * (1f - dampMix * 0.85f) * (1f - rock)
                * Mathf.SmoothStep(0.50f, 0.90f, vertex.Normal.Y);
            sand = sand.Lerp(duneCover, upland * 0.58f);
            sand = sand.Lerp(wrack, Mathf.Clamp(vertex.Color.A, 0f, 1f) * (1f - upland * 0.8f) * 0.26f);
            var stone = rockDark.Lerp(rockPale, Mathf.SmoothStep(0.30f, 0.85f, vertex.Normal.Y));
            return sand.Lerp(stone, rock);
        });
    }

    private IslandHlodPigment ShoalDriftwood(ShaderMaterial material)
    {
        var baseTone = new Color(0.62f, 0.60f, 0.55f).SrgbToLinear();
        return new(new(0.87f, 0f), vertex =>
        {
            float wet = 1f - Mathf.SmoothStep(-0.1f, 0.55f, vertex.Point.Y);
            return baseTone * vertex.Color.SrgbToLinear() * Mathf.Lerp(1f, 0.58f, wet);
        });
    }

    private IslandHlodPigment ShoalBuoyWreck(ShaderMaterial material)
    {
        var rust = new Color(0.36f, 0.21f, 0.14f).SrgbToLinear();
        return new(new(0.68f, 0.22f), vertex =>
        {
            float paint = Mathf.Clamp(vertex.Color.A, 0f, 1f);
            var tint = vertex.Color.SrgbToLinear();
            return rust.Lerp(tint, 0.35f + 0.65f * paint);
        });
    }

    private IslandHlodPigment ShoalRopeTimber(ShaderMaterial material)
    {
        var tarWood = new Color(0.22f, 0.19f, 0.15f).SrgbToLinear();
        var hemp = new Color(0.54f, 0.49f, 0.40f).SrgbToLinear();
        return new(new(0.86f, 0f), vertex =>
        {
            var baseCol = vertex.Uv.Y >= 0.5f ? hemp : tarWood;
            return baseCol * vertex.Color.SrgbToLinear();
        });
    }

    private static IslandHlodPigment Solid(Color albedo, float roughness) => new(new(roughness, 0f), _ => albedo);

    private static IslandHlodPigment VertexTint(float roughness, float gain = 1f) =>
        new(new(roughness, 0f), vertex => vertex.Color.SrgbToLinear() * gain);

    private Image ReadShaderImage(ShaderMaterial material, StringName slot)
    {
        using var value = material.GetShaderParameter(slot);
        if (value.AsGodotObject() is not Texture2D texture)
            throw new InvalidDataException($"Expected {slot} texture on {material.ResourcePath}.");
        return PigmentImage(texture);
    }

    private Image PigmentImage(Texture2D texture)
    {
        if (_images.TryGetValue(texture, out var existing)) return existing;
        var image = texture.GetImage();
        if (image == null || image.IsEmpty())
            throw new InvalidDataException($"Could not read HLOD pigment texture {texture.ResourcePath}.");
        if (image.IsCompressed() && image.Decompress() != Error.Ok)
            throw new InvalidDataException($"Could not decompress HLOD pigment texture {texture.ResourcePath}.");
        image.ClearMipmaps();
        image.Resize(Math.Min(image.GetWidth(), PigmentMapSide), Math.Min(image.GetHeight(), PigmentMapSide), Image.Interpolation.Lanczos);
        _images.Add(texture, image);
        return image;
    }

    private static Color SampleImage(Image image, Vector2 uv, bool repeat)
    {
        if (repeat) uv = new Vector2(Mathf.PosMod(uv.X, 1f), Mathf.PosMod(uv.Y, 1f));
        Vector2 pixel = uv.Clamp(Vector2.Zero, Vector2.One) * ((Vector2)image.GetSize() - Vector2.One);
        int x = Mathf.FloorToInt(pixel.X);
        int y = Mathf.FloorToInt(pixel.Y);
        int right = Math.Min(x + 1, image.GetWidth() - 1);
        int bottom = Math.Min(y + 1, image.GetHeight() - 1);
        var top = image.GetPixel(x, y).Lerp(image.GetPixel(right, y), pixel.X - x);
        var lower = image.GetPixel(x, bottom).Lerp(image.GetPixel(right, bottom), pixel.X - x);
        return top.Lerp(lower, pixel.Y - y).SrgbToLinear();
    }

    public void Dispose()
    {
        foreach (var image in _images.Values) image.Dispose();
        _images.Clear();
    }
}
#endif
