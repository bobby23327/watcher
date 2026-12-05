using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class CloudShaderSource
{
    private const string Root = "res://world/weather/";
    private const string Kernel = Root + "cloud_rendering/";
    internal const string RainInfluenceTable = "rain_field_influences";
    private const int PaintedAtmosphereMode = 0;
    internal static readonly StringName RainEnabled = "rain_field_enabled";
    private static readonly StringName RainInfluenceCount = "rain_field_influence_count";
    private static readonly StringName PouchField = "pouch_field";
    private static readonly StringName AtmosphereMode = "atmosphere_mode";
    private static readonly StringName Vapor = "vapor";
    private static readonly StringName WallFront = "cloud_wall_front";
    private static readonly StringName WallMotion = "cloud_wall_motion";
    private static readonly ConditionalWeakTable<ShaderMaterial, State> Managed = new();
    private static readonly Regex Includes = new("^[ \t]*#include \"([^\"]+)\"[ \t]*$", RegexOptions.Multiline);
    private static readonly Regex Uniforms = new(@"^uniform (\w+) (\w+)(?:\[(\d+)\])?[^;]*;[^\r\n]*", RegexOptions.Multiline);
    private readonly record struct Parameter(string Name, StringName Key);
    private readonly record struct Field(string Type, Parameter Parameter, int Count, int Offset);
    private readonly List<Field> _fields = new();
    private readonly List<Parameter> _textures = new();
    private readonly Dictionary<StringName, Field> _numericLayout = new();
    private readonly Dictionary<StringName, int> _textureLayout = new();
    private readonly List<Field> _shadowFields = new();
    private readonly List<int> _shadowTextures = new();
    private int _slots;

    internal readonly string Trace, Vertex, Resolve, Aurora, Depth;
    internal int ValueCount => _slots * 4;
    internal int TextureCount => _textures.Count;
    internal string TextureName(int index) => _textures[index].Name;
    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\0', Trace, Vertex, Resolve, Aurora, Depth).Replace("\r\n", "\n"))));

    internal CloudShaderSource()
    {
        var samplers = new StringBuilder();
        var block = new StringBuilder("layout(std140, set=0, binding=1) uniform WeatherState {\n");
        var types = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
        string body = Uniforms.Replace(Read(Kernel + "cloud_trace.gdshaderinc"), match => Declare(match, samplers, block, types));
        string weatherBlock = block + "};\n";
        Trace = samplers + weatherBlock + body;
        string auroraBody = Uniforms.Replace(Read(Kernel + "aurora_trace.gdshaderinc"), match => StripSharedUniform(match, types));
        Aurora = weatherBlock + auroraBody;
        Vertex = Read(Kernel + "cloud_resolve_vertex.gdshaderinc");
        Resolve = Read(Kernel + "cloud_resolve.gdshaderinc");
        Depth = Read(Kernel + "cloud_depth.gdshaderinc");
    }

    private static string StripSharedUniform(Match match, Dictionary<string, (string, int)> types)
    {
        string type = match.Groups[1].Value, name = match.Groups[2].Value;
        string array = match.Groups[3].Value;
        int count = array.Length == 0 ? 0 : int.Parse(array);
        if (!types.TryGetValue(name, out var declared) || declared != (type, count))
            throw new InvalidOperationException($"Aurora shader uniform {type} {name} is missing from WeatherState.");
        return "";
    }

    private static string Read(string resource)
    {
        string code = GD.Load<ShaderInclude>(resource).Code.Replace("\r\n", "\n");
        return Includes.Replace(code, match => Read(match.Groups[1].Value));
    }

    private string Declare(Match match, StringBuilder samplers, StringBuilder block, Dictionary<string, (string, int)> types)
    {
        string type = match.Groups[1].Value, name = match.Groups[2].Value;
        string array = match.Groups[3].Value;
        int count = array.Length == 0 ? 0 : int.Parse(array);
        // Both the sky and surface shadows can include the same guarded weather field.
        // Uniform extraction precedes GLSL preprocessing, so assign each name just one binding.
        if (!types.TryAdd(name, (type, count)))
        {
            if (types[name] != (type, count))
                throw new InvalidOperationException($"Conflicting cloud uniform declarations for {name}.");
            return "";
        }
        if (type.StartsWith("sampler", StringComparison.Ordinal))
        {
            samplers.AppendLine($"layout(set=1, binding={_textures.Count}) uniform {type} {name};");
            var parameter = new Parameter(name, name);
            _textureLayout.Add(parameter.Key, _textures.Count);
            if (name.StartsWith("sea_cloud_", StringComparison.Ordinal)) _shadowTextures.Add(_textures.Count);
            _textures.Add(parameter);
            return "";
        }
        block.AppendLine($"layout(offset={16 * _slots}) {type} {name}{(count > 0 ? $"[{count}]" : "")};");
        var field = new Field(type, new(name, name), count, 4 * _slots);
        _fields.Add(field);
        _numericLayout.Add(field.Parameter.Key, field);
        if (name.StartsWith("sea_cloud_", StringComparison.Ordinal) || name is "sea_rain_map_active" or "island_solar_gain")
            _shadowFields.Add(field);
        _slots += Math.Max(count, 1);
        return "";
    }

    internal void Capture(ShaderMaterial sky, SeaCloudShadows.Snapshot shadows, float[] values, Rid[] textures)
    {
        if (values.Length != ValueCount || textures.Length != TextureCount)
            throw new ArgumentException("Cloud capture storage must match the shader layout.");
        Array.Clear(values);
        foreach (var field in _fields)
        {
            using var value = Value(sky, shadows, field.Parameter);
            Pack(values.AsSpan(field.Offset), field, value);
        }
        for (int i = 0; i < textures.Length; i++)
            textures[i] = ReadTexture(sky, shadows, _textures[i]);
    }

    private static Rid ReadTexture(ShaderMaterial sky, SeaCloudShadows.Snapshot shadows, Parameter parameter)
    {
        Texture texture = parameter.Name == "cloud_blue_noise" ? CloudBlueNoise.Atlas : ShadowTexture(shadows, parameter.Name);
        if (texture != null) return texture.GetRid();
        using var value = Value(sky, shadows, parameter);
        texture = value.As<Texture>();
        if (texture == null && !shadows.Active && parameter.Name.StartsWith("sea_cloud_", StringComparison.Ordinal))
        {
            using var fallback = sky.GetShaderParameter(PouchField);
            texture = fallback.As<Texture2D>();
        }
        if (texture == null && CanReuseVapor(sky, parameter.Name))
        {
            using var vapor = sky.GetShaderParameter(Vapor);
            texture = vapor.As<Texture2D>();
        }
        return (texture ?? throw new InvalidOperationException($"Missing cloud texture {parameter.Name}.")).GetRid();
    }

    private static bool CanReuseVapor(ShaderMaterial sky, string name)
    {
        if (name is "atmosphere_sky_view" or "atmosphere_aerial")
        {
            using var mode = sky.GetShaderParameter(AtmosphereMode);
            return mode.AsInt32() == PaintedAtmosphereMode;
        }
        if (name != RainInfluenceTable) return false;
        using var enabled = sky.GetShaderParameter(RainEnabled);
        using var count = sky.GetShaderParameter(RainInfluenceCount);
        return !enabled.AsBool() || count.AsInt32() == 0;
    }

    private static Variant Value(ShaderMaterial sky, SeaCloudShadows.Snapshot shadows, Parameter parameter)
    {
        var shadow = ShadowValue(shadows, parameter.Name);
        return shadow.VariantType == Variant.Type.Nil ? MaterialValue(sky, parameter.Key) : shadow;
    }

    private static Variant MaterialValue(ShaderMaterial sky, StringName key)
    {
        var value = sky.GetShaderParameter(key);
        return value.VariantType == Variant.Type.Nil ? RenderingServer.ShaderGetParameterDefault(sky.Shader.GetRid(), key) : value;
    }

    private static Texture2D ShadowTexture(SeaCloudShadows.Snapshot shadows, string name) => name switch
    {
        "sea_cloud_earlier" => shadows.Far.Earlier,
        "sea_cloud_later" => shadows.Far.Later,
        "sea_cloud_near_earlier" => shadows.Near.Earlier,
        "sea_cloud_near_later" => shadows.Near.Later,
        _ => null
    };

    private static Variant ShadowValue(SeaCloudShadows.Snapshot shadows, string name) => name switch
        {
            "sea_cloud_earlier_projection" => shadows.Far.EarlierProjection,
            "sea_cloud_later_projection" => shadows.Far.LaterProjection,
            "sea_cloud_near_earlier_projection" => shadows.Near.EarlierProjection,
            "sea_cloud_near_later_projection" => shadows.Near.LaterProjection,
            "sea_cloud_center_xz" => shadows.CenterXZ,
            "sea_cloud_far_centers" => new Vector4(shadows.Far.EarlierCenter.X, shadows.Far.EarlierCenter.Y,
                shadows.Far.LaterCenter.X, shadows.Far.LaterCenter.Y),
            "sea_cloud_has_far_centers" => shadows.Active || shadows.RainMapActive,
            "sea_cloud_domain_m" => shadows.Far.DomainMeters,
            "sea_cloud_near_domain_m" => shadows.Near.DomainMeters,
            "sea_cloud_blend" => shadows.Far.Blend,
            "sea_cloud_near_blend" => shadows.Near.Blend,
            "sea_cloud_active" or "sea_cloud_near_active" => shadows.Active ? 1f : 0f,
            "sea_rain_map_active" => shadows.RainMapActive ? 1f : 0f,
            "island_solar_gain" => 1f,
            _ => default(Variant)
        };

    private static void Pack(Span<float> target, Field field, Variant value)
    {
        switch (field.Type)
        {
            case "float" when field.Count > 0:
                var scalars = value.AsFloat32Array();
                for (int i = 0; i < scalars.Length; i++) target[4 * i] = scalars[i];
                break;
            case "vec4" when field.Count > 0:
                var vectors = value.AsVector4Array();
                for (int i = 0; i < vectors.Length; i++) Copy(target[(4 * i)..], vectors[i]);
                break;
            case "float": target[0] = value.AsSingle(); break;
            case "int": target[0] = BitConverter.Int32BitsToSingle(value.AsInt32()); break;
            case "bool": target[0] = BitConverter.Int32BitsToSingle(value.AsBool() ? 1 : 0); break;
            case "vec2":
                var xy = value.AsVector2();
                Copy(target, new(xy.X, xy.Y, 0, 0));
                break;
            case "vec3":
                var xyz = value.AsVector3();
                Copy(target, new(xyz.X, xyz.Y, xyz.Z, 0));
                break;
            case "vec4": Copy(target, value.AsVector4()); break;
            default: throw new NotSupportedException($"Cloud shader uniform type {field.Type}.");
        }
    }

    internal State Track(ShaderMaterial material) => Managed.GetValue(material, sky => new State(this, sky));

    internal static void Set(ShaderMaterial material, StringName name, Variant value)
    {
        using (value)
        {
            if (!Managed.TryGetValue(material, out var state) || (state.Record(name, value) | state.FirstWrite(name)))
                material.SetShaderParameter(name, value);
        }
    }

    internal static void Set(ShaderMaterial material, StringName name, Vector4[] value)
    {
        if (!Managed.TryGetValue(material, out var state) || (state.RecordVectors(name, value) | state.FirstWrite(name)))
            material.SetShaderParameter(name, value);
    }

    internal static void Record(ShaderMaterial material, StringName name, Variant value)
    {
        using (value)
            if (material != null && Managed.TryGetValue(material, out var state)) state.Record(name, value);
    }

    internal static void RecordShadowReceiver(ShaderMaterial material, StringName name, Variant value)
    {
        if ((name == WallFront || name == WallMotion) && Managed.TryGetValue(material, out var state))
            state.Record(name, value);
    }

    internal Vector4 ReadVector(float[] values, StringName name)
    {
        int i = _numericLayout[name].Offset;
        return new(values[i], values[i + 1], values[i + 2], values[i + 3]);
    }

    internal float ReadScalar(float[] values, StringName name) => values[_numericLayout[name].Offset];

    internal sealed class State
    {
        private readonly CloudShaderSource _layout;
        private readonly HashSet<StringName> _written = new();
        private SeaCloudShadows.Snapshot _shadows;
        internal readonly float[] Values;
        internal readonly Rid[] Textures;
        internal long ValueVersion { get; private set; } = 1;
        internal long TextureVersion { get; private set; } = 1;

        internal State(CloudShaderSource layout, ShaderMaterial sky)
        {
            _layout = layout;
            Values = new float[layout.ValueCount];
            Textures = new Rid[layout.TextureCount];
            layout.Capture(sky, default, Values, Textures);
        }

        internal void UpdateShadows(SeaCloudShadows.Snapshot shadows)
        {
            if (_shadows == shadows) return;
            foreach (var field in _layout._shadowFields)
            {
                using var value = ShadowValue(shadows, field.Parameter.Name);
                Write(field, value);
            }
            foreach (int slot in _layout._shadowTextures)
                WriteTexture(slot, ShadowTexture(shadows, _layout._textures[slot].Name)?.GetRid() ?? Texture(PouchField));
            _shadows = shadows;
        }

        internal bool FirstWrite(StringName name) => _written.Add(name);

        internal bool Record(StringName name, Variant value)
        {
            if (_layout._numericLayout.TryGetValue(name, out var field)) return Write(field, value);
            if (!_layout._textureLayout.TryGetValue(name, out int slot)) return true;
            if (value.As<Texture>() is { } texture) return WriteTexture(slot, texture.GetRid());
            if (_layout._textures[slot].Name == RainInfluenceTable) return WriteTexture(slot, Texture(Vapor));
            throw new InvalidOperationException($"Missing cloud texture {name}.");
        }

        internal bool RecordVectors(StringName name, ReadOnlySpan<Vector4> values)
        {
            if (!_layout._numericLayout.TryGetValue(name, out var field)) return true;
            if (field.Type != "vec4" || values.Length != field.Count)
                throw new ArgumentException($"Cloud array {name} must match its shader layout.", nameof(values));
            return WriteValues(Values.AsSpan(field.Offset, field.Count * 4), MemoryMarshal.Cast<Vector4, float>(values));
        }

        internal void RecordScalars(StringName name, ReadOnlySpan<float> values)
        {
            var field = _layout._numericLayout[name];
            if (field.Type != "float" || values.Length != field.Count)
                throw new ArgumentException($"Cloud array {name} must match its shader layout.", nameof(values));
            Span<float> packed = stackalloc float[field.Count * 4];
            packed.Clear();
            for (int i = 0; i < values.Length; i++) packed[i * 4] = values[i];
            WriteValues(Values.AsSpan(field.Offset, packed.Length), packed);
        }

        internal void RecordElement(StringName name, int index, Vector4 value)
        {
            var field = _layout._numericLayout[name];
            if (field.Type != "vec4" || (uint)index >= (uint)field.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var values = MemoryMarshal.CreateReadOnlySpan(ref value, 1);
            WriteValues(Values.AsSpan(field.Offset + 4 * index, 4), MemoryMarshal.Cast<Vector4, float>(values));
        }

        private bool Write(Field field, Variant value)
        {
            int size = 4 * Math.Max(1, field.Count);
            Span<float> packed = stackalloc float[size];
            packed.Clear();
            Pack(packed, field, value);
            return WriteValues(Values.AsSpan(field.Offset, size), packed);
        }

        private bool WriteValues(Span<float> target, ReadOnlySpan<float> values)
        {
            if (MemoryMarshal.AsBytes(target).SequenceEqual(MemoryMarshal.AsBytes(values))) return false;
            values.CopyTo(target);
            ValueVersion++;
            return true;
        }

        private Rid Texture(StringName name) => Textures[_layout._textureLayout[name]];

        private bool WriteTexture(int slot, Rid rid)
        {
            if (Textures[slot] == rid) return false;
            Textures[slot] = rid;
            TextureVersion++;
            return true;
        }
    }

    internal static void Copy(Span<float> target, Vector4 value)
    {
        target[0] = value.X;
        target[1] = value.Y;
        target[2] = value.Z;
        target[3] = value.W;
    }
}
