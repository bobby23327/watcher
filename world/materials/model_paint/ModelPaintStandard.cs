using Godot;
using System;
using System.Collections.Generic;
using System.Text;

internal static class ModelPaintStandard
{
    private static readonly string[] Filter =
        ["nearest", "linear", "nearest_mipmap", "linear_mipmap", "nearest_mipmap_anisotropic", "linear_mipmap_anisotropic"];
    private static readonly string[] TextureChannels = ["r", "g", "b", "a", "gray"];
    private static readonly string[] Blend = ["blend_mix", "blend_add", "blend_sub", "blend_mul", "blend_premul_alpha"];
    private static readonly string[] Cull = ["cull_back", "cull_front", "cull_disabled"];
    private static readonly string[] Depth = ["depth_draw_opaque", "depth_draw_always", "depth_draw_never"];
    private static readonly string[] Diffuse = ["diffuse_burley", "diffuse_lambert", "diffuse_lambert_wrap", "diffuse_toon"];
    private static readonly string[] Specular = ["specular_schlick_ggx", "specular_toon", "specular_disabled"];

    private readonly record struct VariantKey(int Features, int Flags, bool Orm, bool Grow, bool DeepParallax, bool ProximityFade,
        BaseMaterial3D.StencilModeEnum Stencil, BaseMaterial3D.DistanceFadeModeEnum Fade, BaseMaterial3D.BillboardModeEnum Billboard,
        BaseMaterial3D.TextureFilterEnum Filter, BaseMaterial3D.TransparencyEnum Transparency, BaseMaterial3D.BlendModeEnum Blend,
        BaseMaterial3D.CullModeEnum Cull, BaseMaterial3D.DepthDrawModeEnum DepthDraw, BaseMaterial3D.DepthTestEnum DepthTest,
        BaseMaterial3D.DiffuseModeEnum Diffuse, BaseMaterial3D.SpecularModeEnum Specular, BaseMaterial3D.ShadingModeEnum Shading,
        BaseMaterial3D.AlphaAntiAliasing Coverage, BaseMaterial3D.EmissionOperatorEnum Emission, BaseMaterial3D.DetailUV DetailUv,
        BaseMaterial3D.BlendModeEnum DetailBlend, BaseMaterial3D.TextureChannel RoughnessChannel);

    private static readonly Dictionary<VariantKey, string> Sources = new();

    private static VariantKey Key(BaseMaterial3D m)
    {
        int features = 0, flags = 0;
        for (int i = 0; i < (int)BaseMaterial3D.Feature.Max; i++)
            if (m.GetFeature((BaseMaterial3D.Feature)i)) features |= 1 << i;
        for (int i = 0; i < (int)BaseMaterial3D.Flags.Max; i++)
            if (m.GetFlag((BaseMaterial3D.Flags)i)) flags |= 1 << i;
        return new(features, flags, m is OrmMaterial3D, m.Grow, m.HeightmapDeepParallax, m.ProximityFadeEnabled,
            m.StencilMode, m.DistanceFadeMode, m.BillboardMode, m.TextureFilter, m.Transparency,
            m.BlendMode, m.CullMode, m.DepthDrawMode, m.DepthTest, m.DiffuseMode, m.SpecularMode,
            m.ShadingMode, m.AlphaAntialiasingMode, m.EmissionOperator, m.DetailUVLayer, m.DetailBlendMode, m.RoughnessTextureChannel);
    }

    // These uniforms are the ones set by the engine on the original material RID.
    // Numeric parameters and texture replacements remain live on the caller's BaseMaterial3D.
    internal static string Source(BaseMaterial3D material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var key = Key(material);
        if (Sources.TryGetValue(key, out string source)) return source;
        source = NeedsNativePass(material) ? null : Build(material);
        Sources.Add(key, source);
        return source;
    }

    private static string Build(BaseMaterial3D material)
    {
        var program = new Program(material);
        program.Coordinates();
        program.Height();
        program.Pigment();
        program.Surface();
        program.Wear();
        program.Transmission();
        program.Detail();
        program.Coverage();
        program.DistanceFade();
        return $"shader_type spatial;\nrender_mode {string.Join(", ", Modes(material))};\n{program.Uniforms}\n" +
            $"void vertex() {{\n{program.Vertex}}}\nvoid fragment() {{\n{program.Fragment}}}\n";
    }

    private static bool NeedsNativePass(BaseMaterial3D m) =>
        m.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded || m.BillboardMode != BaseMaterial3D.BillboardModeEnum.Disabled ||
        m.UsePointSize || m.UseParticleTrails || m.FixedSize || m.AlbedoTextureMsdf || m.UseFovOverride || m.UseZClipScale ||
        m.StencilMode != BaseMaterial3D.StencilModeEnum.Disabled || m.RefractionEnabled || m.ProximityFadeEnabled;

    private static List<string> Modes(BaseMaterial3D m)
    {
        var result = new List<string> { Blend[(int)m.BlendMode], Cull[(int)m.CullMode], Depth[(int)m.DepthDrawMode],
            Diffuse[(int)m.DiffuseMode], Specular[(int)m.SpecularMode] };
        if (m.ShadingMode == BaseMaterial3D.ShadingModeEnum.PerVertex) result.Add("vertex_lighting");
        if (m.NoDepthTest) result.Add("depth_test_disabled");
        else if (m.DepthTest == BaseMaterial3D.DepthTestEnum.Inverted) result.Add("depth_test_inverted");
        if (m.DisableFog) result.Add("fog_disabled");
        if (m.DisableAmbientLight) result.Add("ambient_light_disabled");
        if (m.DisableReceiveShadows) result.Add("shadows_disabled");
        if (m.DisableSpecularOcclusion) result.Add("specular_occlusion_disabled");
        if (m.ShadowToOpacity) result.Add("shadow_to_opacity");
        if (m.SubsurfScatterEnabled && m.SubsurfScatterSkinMode) result.Add("sss_mode_skin");
        if (m.Transparency == BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass) result.Add("depth_prepass_alpha");
        if (CoverageAA(m)) result.Add(m.AlphaAntialiasingMode == BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverage
            ? "alpha_to_coverage" : "alpha_to_coverage_and_one");
        return result;
    }

    private static bool CoverageAA(BaseMaterial3D m) =>
        m.Transparency is BaseMaterial3D.TransparencyEnum.AlphaHash or BaseMaterial3D.TransparencyEnum.AlphaScissor &&
        m.AlphaAntialiasingMode != BaseMaterial3D.AlphaAntiAliasing.Off;

    private sealed class Program(BaseMaterial3D m)
    {
        internal readonly StringBuilder Uniforms = new(), Vertex = new(), Fragment = new();

        private void Uniform(string declaration) => Uniforms.AppendLine($"uniform {declaration};");
        private void Write(string statement) => Fragment.AppendLine("\t" + statement);

        private string Map(string name, string hint, bool uv2 = false)
        {
            string sampler = "texture_" + name;
            string repeat = m.TextureRepeat ? "repeat_enable" : "repeat_disable";
            Uniform($"sampler2D {sampler} : {hint}, filter_{Filter[(int)m.TextureFilter]}, {repeat}");
            bool tri = uv2 ? m.UV2Triplanar : m.Uv1Triplanar;
            int set = uv2 ? 2 : 1;
            if (tri) return $"model_triplanar({sampler}, model_pos{set}, model_axis{set})";
            string uv = uv2 ? "UV2" : "UV";
            if (m.HeightmapEnabled && !m.Uv1Triplanar)
            {
                if (!uv2) uv = "model_relief_uv";
                else if (m.DetailEnabled && m.DetailUVLayer == BaseMaterial3D.DetailUV.UV2) uv = "(UV2 - model_relief_uv)";
            }
            return $"texture({sampler}, {uv})";
        }

        internal void Coordinates()
        {
            if (m.Uv1Triplanar || m.UV2Triplanar)
                Uniforms.AppendLine("""
                    vec4 model_triplanar(sampler2D tex, vec3 p, vec3 w) {
                        return w.x * texture(tex, vec2(-p.z, p.y)) + w.y * texture(tex, p.xz) + w.z * texture(tex, p.xy);
                    }
                    """);
            if (m.Uv1Triplanar || m.UV2Triplanar) TriplanarBasis();
            Project(1, m.Uv1Triplanar, m.Uv1WorldTriplanar);
            if (m.DetailUVLayer == BaseMaterial3D.DetailUV.UV2 || m.AOOnUV2 || m.EmissionOnUV2)
                Project(2, m.UV2Triplanar, m.UV2WorldTriplanar);
            if (m.Grow)
            {
                Uniform("float grow");
                Vertex.AppendLine("    VERTEX += NORMAL * grow;");
            }
        }

        private void TriplanarBasis()
        {
            string normal = m.Uv1WorldTriplanar ? "MODEL_NORMAL_MATRIX * NORMAL" : "NORMAL";
            Vertex.AppendLine($"    vec3 model_weights = abs({normal});");
            Vertex.AppendLine("    TANGENT = normalize(vec3(model_weights.y + model_weights.z, 0.0, -model_weights.x));");
            Vertex.AppendLine("    BINORMAL = normalize(vec3(0.0, model_weights.x + model_weights.z, -model_weights.y));");
            if (m.Uv1WorldTriplanar)
                Vertex.AppendLine("    TANGENT = inverse(MODEL_NORMAL_MATRIX) * TANGENT; BINORMAL = inverse(MODEL_NORMAL_MATRIX) * BINORMAL;");
        }

        private void Project(int set, bool tri, bool world)
        {
            string prefix = $"uv{set}", uv = set == 1 ? "UV" : "UV2";
            Uniform($"vec3 {prefix}_scale");
            Uniform($"vec3 {prefix}_offset");
            if (!tri)
            {
                if (set == 1 || m.DetailUVLayer == BaseMaterial3D.DetailUV.UV2)
                    Vertex.AppendLine($"    {uv} = {uv} * {prefix}_scale.xy + {prefix}_offset.xy;");
                return;
            }
            Uniform($"float {prefix}_blend_sharpness");
            Uniforms.AppendLine($"varying vec3 model_pos{set};\nvarying vec3 model_axis{set};");
            string point = world ? "(MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz" : "VERTEX";
            string normal = world ? "normalize(MODEL_NORMAL_MATRIX * NORMAL)" : "NORMAL";
            Vertex.AppendLine($"    model_pos{set} = ({point} * {prefix}_scale + {prefix}_offset) * vec3(1,-1,1);");
            Vertex.AppendLine($"    model_axis{set} = pow(abs({normal}), vec3({prefix}_blend_sharpness));");
            Vertex.AppendLine($"    model_axis{set} /= max(dot(model_axis{set}, vec3(1)), 0.000001);");
        }

        internal void Height()
        {
            if (!m.HeightmapEnabled || m.Uv1Triplanar) return;
            string filter = Filter[(int)m.TextureFilter].Replace("nearest", "linear");
            string repeat = m.TextureRepeat ? "repeat_enable" : "repeat_disable";
            Uniform($"sampler2D texture_heightmap : hint_default_black, filter_{filter}, {repeat}");
            Uniform("float heightmap_scale");
            Uniform("vec2 heightmap_flip");
            string sample = m.HeightmapFlipTexture ? "texture(texture_heightmap, p).r" : "1.0 - texture(texture_heightmap, p).r";
            Uniforms.AppendLine($"float model_relief(vec2 p) {{ return {sample}; }}");
            Write("vec3 sight = normalize(normalize(EYE_OFFSET - VERTEX) * mat3(TANGENT * heightmap_flip.x, -BINORMAL * heightmap_flip.y, NORMAL));");
            Write("vec2 model_shift = sight.xy * heightmap_scale * 0.01;");
            if (!m.HeightmapDeepParallax)
                Write("vec2 model_relief_uv = UV - model_shift * model_relief(UV);");
            else DeepHeight();
        }

        private void DeepHeight()
        {
            Uniform("int heightmap_min_layers");
            Uniform("int heightmap_max_layers");
            Write("""
                float step_depth = 1.0 / mix(float(heightmap_max_layers), float(heightmap_min_layers), abs(sight.z));
                vec2 offset_step = model_shift * step_depth;
                vec2 model_relief_uv = UV;
                float ray_depth = 0.0;
                float surface_depth = model_relief(model_relief_uv);
                while (ray_depth < surface_depth) {
                    model_relief_uv -= offset_step;
                    ray_depth += step_depth;
                    surface_depth = model_relief(model_relief_uv);
                }
                float crossed = surface_depth - ray_depth;
                float previous = model_relief(model_relief_uv + offset_step) - ray_depth + step_depth;
                if (previous != crossed) model_relief_uv += offset_step * crossed / (crossed - previous);
                """);
        }

        internal void Pigment()
        {
            Uniform("vec4 albedo : source_color");
            Write($"vec4 base = {Map("albedo", "source_color")};");
            if (m.VertexColorIsSrgb || m.AlbedoTextureForceSrgb)
                Uniforms.AppendLine("""
                    vec3 model_linear(vec3 v) {
                        return mix(pow((v + 0.055) / 1.055, vec3(2.4)), v / 12.92, lessThan(v, vec3(0.04045)));
                    }
                    """);
            if (m.VertexColorIsSrgb) Vertex.AppendLine("    if (!OUTPUT_IS_SRGB) COLOR.rgb = model_linear(COLOR.rgb);");
            if (m.AlbedoTextureForceSrgb) Write("base.rgb = model_linear(base.rgb);");
            if (m.VertexColorUseAsAlbedo) Write("base *= COLOR;");
            Write("ALBEDO = base.rgb * albedo.rgb;");
        }

        internal void Surface()
        {
            if (m is OrmMaterial3D) Write($"vec3 channels = {Map("orm", "hint_roughness_g")}.rgb; ROUGHNESS = channels.g; METALLIC = channels.b;");
            else
            {
                Uniform("float roughness");
                Uniform("float metallic");
                Uniform("float specular");
                Uniform("vec4 metallic_texture_channel");
                string channel = TextureChannels[(int)m.RoughnessTextureChannel];
                string rough = Map("roughness", "hint_roughness_" + channel);
                string sample = channel == "gray" ? $"dot({rough}.rgb, vec3(1.0 / 3.0))" : $"{rough}.{channel}";
                Write($"ROUGHNESS = roughness * {sample};");
                Write($"METALLIC = metallic * dot({Map("metallic", "hint_default_white")}, metallic_texture_channel);");
                Write("SPECULAR = specular;");
                if (m.ShadingMode == BaseMaterial3D.ShadingModeEnum.PerVertex) Vertex.AppendLine("    ROUGHNESS = roughness;");
            }
            if (m.NormalEnabled)
            {
                Uniform("float normal_scale");
                Write($"NORMAL_MAP = {Map("normal", "hint_roughness_normal")}.rgb; NORMAL_MAP_DEPTH = normal_scale;");
            }
            if (m.BentNormalEnabled) Write($"BENT_NORMAL_MAP = {Map("bent_normal", "hint_roughness_normal")}.rgb;");
            if (!m.AOEnabled) return;
            Uniform("float ao_light_affect");
            Write("AO_LIGHT_AFFECT = ao_light_affect;");
            if (m is OrmMaterial3D) Write("AO = channels.r;");
            else
            {
                Uniform("vec4 ao_texture_channel");
                Write($"AO = dot({Map("ambient_occlusion", "hint_default_white", m.AOOnUV2)}, ao_texture_channel);");
            }
        }

        internal void Wear()
        {
            if (m.EmissionEnabled)
            {
                string op = m.EmissionOperator == BaseMaterial3D.EmissionOperatorEnum.Add ? "+" : "*";
                Uniform("vec4 emission : source_color");
                Uniform("float emission_energy");
                Write($"EMISSION = (emission.rgb {op} {Map("emission", "source_color, hint_default_black", m.EmissionOnUV2)}.rgb) * emission_energy;");
            }
            if (m.RimEnabled)
            {
                Uniform("float rim");
                Uniform("float rim_tint");
                Write($"vec2 edge_coat = {Map("rim", "hint_default_white")}.rg; RIM = rim * edge_coat.x; RIM_TINT = rim_tint * edge_coat.y;");
            }
            if (m.ClearcoatEnabled)
            {
                Uniform("float clearcoat");
                Uniform("float clearcoat_roughness");
                Write($"vec2 coat = {Map("clearcoat", "hint_default_white")}.rg; CLEARCOAT = clearcoat * coat.r; CLEARCOAT_ROUGHNESS = clearcoat_roughness * coat.g;");
            }
            if (m.AnisotropyEnabled)
            {
                Uniform("float anisotropy_ratio");
                Write($"vec4 flow = {Map("flowmap", "hint_anisotropy")}; ANISOTROPY = flow.a * anisotropy_ratio; ANISOTROPY_FLOW = 2.0 * flow.rg - 1.0;");
            }
        }

        internal void Transmission()
        {
            if (m.SubsurfScatterEnabled)
            {
                Uniform("float subsurface_scattering_strength");
                Write($"SSS_STRENGTH = subsurface_scattering_strength * {Map("subsurface_scattering", "hint_default_white")}.r;");
            }
            if (m.SubsurfScatterTransmittanceEnabled)
            {
                Uniform("vec4 transmittance_color : source_color");
                Uniform("float transmittance_depth");
                Uniform("float transmittance_boost");
                Write($"SSS_TRANSMITTANCE_COLOR = transmittance_color * {Map("subsurface_transmittance", "source_color, hint_default_white")};");
                Write("SSS_TRANSMITTANCE_DEPTH = transmittance_depth; SSS_TRANSMITTANCE_BOOST = transmittance_boost;");
            }
            if (m.BacklightEnabled)
            {
                Uniform("vec4 backlight : source_color");
                Write($"BACKLIGHT = backlight.rgb + {Map("backlight", "source_color, hint_default_black")}.rgb;");
            }
        }

        internal void Detail()
        {
            if (!m.DetailEnabled) return;
            bool uv2 = m.DetailUVLayer == BaseMaterial3D.DetailUV.UV2;
            Write($"vec4 overlay = {Map("detail_albedo", "source_color", uv2)};");
            Write($"float detail_weight = overlay.a * {Map("detail_mask", "hint_default_white")}.r;");
            string over = m.DetailBlendMode switch
            {
                BaseMaterial3D.BlendModeEnum.Add => "ALBEDO + overlay.rgb",
                BaseMaterial3D.BlendModeEnum.Sub => "ALBEDO - overlay.rgb",
                BaseMaterial3D.BlendModeEnum.Mul => "ALBEDO * overlay.rgb",
                _ => "overlay.rgb"
            };
            Write($"ALBEDO = mix(ALBEDO, {over}, detail_weight);");
            Write($"NORMAL_MAP = mix(NORMAL_MAP, {Map("detail_normal", "hint_normal", uv2)}.rgb, detail_weight);");
        }

        internal void DistanceFade()
        {
            var mode = m.DistanceFadeMode;
            if (mode == BaseMaterial3D.DistanceFadeModeEnum.Disabled) return;
            Uniform("float distance_fade_min");
            Uniform("float distance_fade_max");
            string distance = mode == BaseMaterial3D.DistanceFadeModeEnum.ObjectDither
                ? "length(VIEW_MATRIX * MODEL_MATRIX[3])" : "length(VERTEX)";
            Write($"float model_fade = smoothstep(distance_fade_min, distance_fade_max, {distance});");
            if (mode == BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha) Write("ALPHA *= model_fade;");
            else
            {
                Write("float model_dither = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));");
                Write("if (model_fade < max(0.001, model_dither)) discard;");
            }
        }

        internal void Coverage()
        {
            if (m.Transparency != BaseMaterial3D.TransparencyEnum.Disabled || m.ShadowToOpacity || m.DistanceFadeMode == BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha)
                Write("ALPHA *= base.a * albedo.a;");
            if (m.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
            {
                Uniform("float alpha_scissor_threshold");
                Write("ALPHA_SCISSOR_THRESHOLD = alpha_scissor_threshold;");
            }
            if (m.Transparency == BaseMaterial3D.TransparencyEnum.AlphaHash)
            {
                Uniform("float alpha_hash_scale");
                Write("ALPHA_HASH_SCALE = alpha_hash_scale;");
            }
            if (CoverageAA(m))
            {
                Uniform("float alpha_antialiasing_edge");
                Uniform("ivec2 albedo_texture_size");
                Write("ALPHA_ANTIALIASING_EDGE = alpha_antialiasing_edge; ALPHA_TEXTURE_COORDINATE = UV * vec2(albedo_texture_size);");
            }
        }
    }
}