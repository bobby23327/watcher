using Godot;
using System;

internal static class BasaltBouncePigment
{
    private const float WetBandBottom = 6.5f, DryBandTop = 17.8f;
    private const int PigmentResolution = 64;
    private static readonly Color WetRock = new(0.006f, 0.012f, 0.017f);
    private static readonly Color DryRock = new(0.071f, 0.091f, 0.104f);
    private static readonly Color Salt = new(0.38f, 0.44f, 0.45f);

    public static ArrayMesh Project(ArrayMesh source)
    {
        if (source.GetSurfaceCount() != 1)
            throw new InvalidOperationException("The island must provide a single basalt surface.");
        var arrays = source.SurfaceGetArrays(0);
        var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var uv = new Vector2[positions.Length];
        var deposits = new FastNoiseLite { Seed = Geology.GeologySeed, Frequency = 0.65f };
        for (int index = 0; index < uv.Length; index++)
        {
            var stone = positions[index];
            var exposure = Mathf.SmoothStep(WetBandBottom, DryBandTop, stone.Y);
            var variation = 0.5f + 0.5f * deposits.GetNoise3Dv(stone);
            uv[index] = new Vector2(TexelCenter(exposure), TexelCenter(variation));
        }
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        var proxy = new ArrayMesh();
        proxy.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        proxy.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoTexture = Pigments() });
        return proxy;
    }

    private static float TexelCenter(float value) =>
        (Mathf.Clamp(value, 0, 1) * (PigmentResolution - 1) + 0.5f) / PigmentResolution;

    private static Texture2D Pigments()
    {
        var image = Image.CreateEmpty(PigmentResolution, PigmentResolution, false, Image.Format.Rgb8);
        for (int y = 0; y < PigmentResolution; y++)
        {
            float deposit = (float)y / (PigmentResolution - 1);
            for (int x = 0; x < PigmentResolution; x++)
            {
                float dry = (float)x / (PigmentResolution - 1);
                var rock = WetRock.Lerp(DryRock, dry * (1.0f - Mathf.SmoothStep(0.48f, 0.7f, deposit)));
                var salt = dry * Mathf.SmoothStep(0.64f, 0.85f, deposit) * 0.3f;
                image.SetPixel(x, y, rock.Lerp(Salt, salt).LinearToSrgb());
            }
        }
        return ImageTexture.CreateFromImage(image);
    }
}
