#include "res://world/ecology/shore_fields.gdshaderinc"

struct RockHabitat {
    float elevation;
    float film;
    float shells;
    float mud;
    float black_lichen;
    float salt;
    float orange;
    float moss;
    float bare_edge;
    float puddle;
};

RockHabitat rock_habitat(vec3 p, vec3 n, float joint, float rain, bool pier) {
    vec4 climate = coast_climate(p.xz);
    float energy = facing_sea(n, climate.r);
    float elevation = p.y - mean_tide_m - climate.a * reference_offshore_rise_m;
    float zone = elevation + tidal_amplitude_m;
    float patch = colony_patch(p);
    float coast = pier ? 1.0 : 1.0 - smoothstep(10.0, 23.0, abs((climate.b - 0.5) * 2.0 * SIGNED_SHORE_RANGE_M));
    float drench = zone - 0.38 * energy + 0.19 * (patch - 0.5);
    float emersion = 1.0 - acos(clamp(elevation / tidal_amplitude_m, -1.0, 1.0)) / PI;
    float low = (1.0 - smoothstep(0.21, 0.63, drench)) * (1.0 - 0.19 * emersion * climate.g);
    float middle = (1.0 - low) * (1.0 - smoothstep(1.55, 2.22, drench));
    float spray = smoothstep(1.48, 2.16, zone) * (1.0 - smoothstep(3.3, 4.55, drench));
    float upper = smoothstep(3.4, 4.4, zone);
    float cap = smoothstep(0.68, 0.94, n.y);
    float relief = pier ? 0.50 : coast_deposits(p.xz).a;
    float cavity = smoothstep(0.52, 0.77, relief);
    float rim = 1.0 - smoothstep(0.14, 0.49, relief);
    float topsoil = cap * upper * cavity;
    return RockHabitat(elevation, coast * low, coast * middle * smoothstep(0.12, 0.42, energy * patch),
        coast * middle * (1.0 - energy) * (0.55 + 0.45 * patch), coast * spray * smoothstep(0.22, 0.65, patch),
        coast * spray * energy * (0.18 + 0.82 * joint) * (0.48 + 0.52 * climate.g),
        coast * upper * energy * smoothstep(0.66, 0.88, patch) * (0.35 + 0.65 * rim),
        upper * max(topsoil, cap * (1.0 - climate.g) * 0.61) * (0.45 + 0.55 * patch),
        rim * upper * (1.0 - 0.66 * cap) * climate.g, topsoil * rain);
}

// Meter-scale pigment strokes survive the island's oil-paint pass. Mipmaps resolve them into quiet values at patrol distance.
global uniform sampler2D littoral_basalt_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_shell_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_salt_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_lichen_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
const vec3 PIGMENT_LUMA = vec3(0.2126, 0.7152, 0.0722);

vec3 stone_paint(sampler2D tile, vec3 p, vec3 weights, vec3 dx, vec3 dy) {
    vec3 load = vec3(0.0);
    if (weights.x > 0.005) load += weights.x * textureGrad(tile, p.zy, dx.zy, dy.zy).rgb;
    if (weights.y > 0.005) load += weights.y * textureGrad(tile, p.xz, dx.xz, dy.xz).rgb;
    if (weights.z > 0.005) load += weights.z * textureGrad(tile, p.xy, dx.xy, dy.xy).rgb;
    return load;
}

#include "res://world/ecology/rock_moss.gdshaderinc"

vec3 shore_pigment(vec3 p, vec3 n, RockHabitat h, inout vec3 color) {
    vec3 w = pow(abs(n), vec3(7.0));
    w /= max(dot(w, vec3(1.0)), 0.001);
    vec3 tile = p / 1.24;
#ifdef BASALT_BRUSH_VARIATION
    tile = coastal_brush_point(p) / 1.24;
#endif
    tile += 0.11 * sin(tile.yzx * 0.73 + tile.zxy * 0.41);
    vec3 dx = dFdx(tile), dy = dFdy(tile);
    vec3 basalt = stone_paint(littoral_basalt_paint, tile, w, dx, dy);
    vec3 pigment = basalt;
    if (h.shells > 0.008) {
        vec3 shell = stone_paint(littoral_shell_paint, tile * 1.38 + vec3(0.23), w, dx * 1.38, dy * 1.38);
        pigment = mix(pigment, shell, h.shells);
    }
    if (h.salt > 0.008) {
        vec3 salt = stone_paint(littoral_salt_paint, tile * 0.81, w, dx * 0.81, dy * 0.81);
        pigment = mix(pigment, salt, min(0.74, h.salt));
    }
    if (max(h.orange, h.black_lichen) > 0.008) {
        vec3 lichen = stone_paint(littoral_lichen_paint, tile + vec3(0.47), w, dx, dy);
        pigment = mix(pigment, vec3(dot(lichen, PIGMENT_LUMA)) * vec3(0.65, 0.70, 0.65), h.black_lichen);
        pigment = mix(pigment, lichen, h.orange);
    }
    color = color * (0.76 + basalt * 0.90) + min(pigment, vec3(0.22)) * (0.42 + 0.32 * h.shells);
    return pigment;
}

void rock_brush_relief(vec3 p, vec3 n, float value, float relief, mat3 view, inout vec3 shading_normal) {
    vec3 dx = dFdx(p), dy = dFdy(p);
    vec3 tx = cross(dy, n), ty = cross(n, dx);
    float area = dot(dx, tx);
    vec3 tilt = (tx * dFdx(value) + ty * dFdy(value)) * sign(area) / max(abs(area), 0.0000001);
    shading_normal = normalize(shading_normal - view * clamp(tilt * relief, vec3(-0.09), vec3(0.09)));
}

void living_rock(vec3 p, vec3 n, float joint, float rain, bool pier, inout vec3 color,
        inout float rough, inout vec3 shading_normal, mat3 view) {
    RockHabitat h = rock_habitat(p, n, joint, rain, pier);
    vec3 paint = shore_pigment(p, n, h, color);
    float value = dot(paint, PIGMENT_LUMA);
    float stroke = smoothstep(0.018, 0.14, value);
    color = mix(color, color * 1.16 + vec3(0.012, 0.012, 0.010), 0.63 * h.bare_edge);
    color = mix(color, vec3(0.022, 0.040, 0.024), 0.77 * h.mud);
    color = mix(color, mix(vec3(0.019, 0.022, 0.014), vec3(0.012, 0.029, 0.024), stroke), 0.76 * h.film);
    rough = mix(rough, 0.86, max(max(h.salt, h.moss), max(h.bare_edge, h.black_lichen)));
    rough = mix(rough, 0.27, h.mud);
    rough = mix(rough, mix(0.75, 0.90, stroke), h.shells);
    rough = mix(rough, mix(0.05, 0.12, stroke), h.film);
    if (!pier) value = paint_moss(p, n, joint, h, value, color, rough);
    rough = mix(rough, 0.09, h.puddle);
    color *= 1.0 - 0.44 * h.puddle;
    rock_brush_relief(p, n, value, (0.004 + 0.009 * h.shells) * (1.0 - h.film), view, shading_normal);
}
