using Godot;
using System.Collections.Generic;

internal sealed class ModelPaintPrograms
{
    internal readonly record struct Key(string Source, Shader Original, bool SkinUv);
    internal sealed class Program(Key key, Shader shader)
    {
        internal readonly Key Key = key;
        internal readonly Shader Shader = shader;
        internal int Users;
    }

    private readonly Dictionary<Key, Program> _variants = new();

    internal Program Acquire(string source, Shader original, bool skinUv)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        var key = new Key(source, original, skinUv);
        if (!_variants.TryGetValue(key, out var program))
        {
            Shader shader = null;
            if (ModelPaintShaderSource.TryCompose(source, original?.ResourcePath ?? "", skinUv, out string painted))
            {
                shader = new Shader { Code = painted };
                if (original != null) CopyDefaultTextures(original, shader);
            }
            // All copies of an authored effect can share the decision to keep its native pipeline.
            program = new(key, shader);
            _variants.Add(key, program);
        }
        program.Users++;
        return program;
    }

    private static void CopyDefaultTextures(Shader source, Shader destination)
    {
        foreach (var item in source.GetShaderUniformList())
        {
            var uniform = item.AsGodotDictionary();
            if (uniform["type"].AsInt32() != (int)Variant.Type.Object) continue;
            using var name = uniform["name"].AsStringName();
            if (source.GetDefaultTextureParameter(name) is { } texture) destination.SetDefaultTextureParameter(name, texture);
        }
    }

    internal void Release(Program program)
    {
        if (program == null || --program.Users != 0) return;
        _variants.Remove(program.Key);
        if (GodotObject.IsInstanceValid(program.Shader)) program.Shader.Dispose();
    }
}
