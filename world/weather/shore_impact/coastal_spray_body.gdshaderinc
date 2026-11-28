uniform sampler2D surge_body : repeat_disable, filter_linear;

const vec2 BREAKER_DEPTH_M = vec2(0.62, 3.10);
const float LIP_DEPTH_FRACTION = 0.40;
const vec2 BODY_ROOT_BLEND_V = vec2(0.05, 0.23);
const float BODY_ROOT_OVERLAP_M = 0.24;
const float DRAINING_FILM_DEPTH_M = 0.30;
const vec2 BODY_WATER_FADE_M = vec2(0.0, 0.16);
const float WATER_FRESNEL_F0 = 0.0204;

int mirrored_body_vertex(int index) {
    if (index == 0 || index == BODY_VERTICES - 1) return BODY_VERTICES - 1 - index;
    int station = (index - 1) / BODY_SECTORS;
    return 1 + (BODY_STATIONS - 1 - station) * BODY_SECTORS + (index - 1) % BODY_SECTORS;
}

vec4 body_vertex_texel(int index, vec3 rows) {
    vec2 size = vec2(textureSize(surge_body, 0));
    vec2 before = (vec2(float(index), rows.x) + 0.5) / size;
    vec2 after = (vec2(float(index), rows.y) + 0.5) / size;
    return mix(textureLod(surge_body, before, 0.0), textureLod(surge_body, after, 0.0), rows.z);
}

vec3 breaker_lip_displacement(int index, float crown, vec3 outward) {
    // Follow the same strand around each section as the cross-section changes shape.
    int ring = clamp(index - 1, 0, BODY_STATIONS * BODY_SECTORS - 1);
    float angle = TAU * float(ring % BODY_SECTORS) / float(BODY_SECTORS);
    vec3 feature = vec3(float(ring / BODY_SECTORS) * 0.12 + seed, 0.28 * cos(angle), 0.28 * sin(angle));
    float fingers = textureLod(spray_billows, feature + vec3(0.0, -0.28 * life, 0.0), 0.0).g - 0.47;
    float stretch = smoothstep(0.11, 0.60, crown) * sin(PI * life);
    return (WORLD_UP + 0.65 * outward) * (mix(0.45, 1.55, throw_scale) * stretch * fingers);
}

vec2 body_water_contact(vec3 coast, float atlas_v, float launch_m, float height_m) {
    float clearance = coast.y - u_TideLevel;
    float root = 1.0 - smoothstep(BODY_ROOT_BLEND_V.x, BODY_ROOT_BLEND_V.y, ATLAS_WATERLINE_V - atlas_v);
    if (!use_spray_history || (root <= 0.0 && clearance >= FULL_CONTACT_HEIGHT_M)) return vec2(coast.y, clearance);
    float water_m = spray_water_height(coast.xz);
    // Bury the bottom of the baked root band while the free crest keeps its launch trajectory.
    float root_top_m = launch_m + BODY_ROOT_BLEND_V.x * height_m;
    float y = coast.y + root * min(0.0, water_m - BODY_ROOT_OVERLAP_M - root_top_m);
    return vec2(y, y - water_m);
}

SprayDrawPose project_water_body(vec3 origin, vec3 outward, float age, int index, mat3 frame, mat4 view, mat4 projection,
        out vec2 atlas_uv, out float stretch_m) {
    bool mirror = surge_side() < 0.0;
    if (mirror) index = mirrored_body_vertex(index);
    vec3 rows = surge_pose_rows(life);
    vec4 parcel = body_vertex_texel(index, rows);
    vec3 normal = body_vertex_texel(index + BODY_VERTICES, rows).rgb * 2.0 - 1.0;
    atlas_uv = parcel.xy;
    if (mirror) { parcel.x = 1.0 - parcel.x; normal.x = -normal.x; }
    float crown = surge_crown(parcel.y);
    float base_depth = mix(BREAKER_DEPTH_M.x, BREAKER_DEPTH_M.y, throw_scale);
    float depth_m = base_depth * mix(1.0, LIP_DEPTH_FRACTION, clamp(crown, 0.0, 1.0));
    vec3 offset = surge_offset(parcel.xy, outward, local_wind(origin), age, life);
    offset += breaker_lip_displacement(index, crown, outward);
    vec3 coast = (coast_from_world * vec4(origin + offset + outward * ((parcel.z - 0.5) * depth_m), 1.0)).xyz;
    coast = keep_surge_off_rock(coast);
    vec2 dimensions = surge_dimensions();
    vec2 contact = body_water_contact(coast, parcel.y, coast.y - offset.y, dimensions.y);
    stretch_m = max(0.0, coast.y - contact.x - BODY_ROOT_OVERLAP_M);
    coast.y = contact.x;
    vec3 point = (view * inverse(coast_from_world) * vec4(coast, 1.0)).xyz;
    normal /= vec3(dimensions, depth_m);
    normal.xy -= normal.z * wing_slopes(parcel.xy);
    normal.y += normal.z * (parcel.z - 0.5) * base_depth * (1.0 - LIP_DEPTH_FRACTION) / (dimensions.y * SURGE_ATLAS_COVERAGE);
    vec3 optical_normal = normalize(mat3(view) * frame * normal) * (0.12 + 0.88 * parcel.a);
    return SprayDrawPose(projection * vec4(point, 1.0), point, mat3(view) * frame, optical_normal, vec4(coast, contact.y));
}

struct BodySurface { vec3 color; vec3 normal; float opacity; float foam; vec3 positive; vec3 negative; };

struct BreakerSkin { float foam; float coverage; vec2 slope; };

BreakerSkin breaker_skin(vec2 uv, AdvectedSprayFrames frames, float thickness, float upward, float layer) {
    vec2 section = mix(texture(surge_density, frames.earlier).rg, texture(surge_density, frames.later).rg, frames.blend);
    vec2 scale = surge_dimensions() * FILAMENT_TILES_PER_M;
    vec4 strand = advected_filaments(uv, frames.velocity, scale, mat2(dFdx(uv) * scale, dFdy(uv) * scale));
    float lip = smoothstep(0.08, 0.72, surge_crown(uv.y));
    vec2 lace_uv = (uv - vec2(0.5, ATLAS_WATERLINE_V)) * vec2(1.31, 1.12) + vec2(0.50, 0.93);
    lace_uv += 0.045 * sin(vec2(5.2 * uv.y + seed, 4.6 * uv.x) - 3.1 * life) - 0.65 * frames.velocity;
    vec4 lace = texture(crest_lace_variants, vec3(lace_uv, layer));
    float white = lace.a * smoothstep(0.19, 0.86, lace.g) * (0.3 + 0.7 * lip);
    float aeration = 0.39 * lip + 0.22 * max(0.0, upward) + 0.21 * (1.0 - thickness) + 0.38 * strand.r - 0.25 * section.g;
    vec2 size_m = surge_dimensions();
    float grain = resolved_foam_grain(uv, frames.velocity, size_m, mat2(dFdx(uv) * size_m, dFdy(uv) * size_m));
    float foam = smoothstep(0.23, 0.79, aeration + 0.29 * white + 0.43 * grain) * section.r;
    float solid = smoothstep(0.05, 0.63, thickness + 0.35 * section.g);
    float coverage = section.r * mix(0.10 + 0.58 * strand.r + 0.32 * white, 0.88, solid * (1.0 - 0.80 * lip));
    vec2 slope = (strand.ba - 0.5) * mix(0.31, 0.12, foam);
    if (surge_side() < 0.0) slope.x = -slope.x;
    return BreakerSkin(foam, coverage, slope);
}

BodySurface breaker_surface(vec3 view_dir, vec2 atlas_uv, float layer, float root_stretch_m) {
    vec3 optical_normal = spray_uv_or_mist_radii;
    float thickness = clamp(length(optical_normal), 0.01, 1.0);
    vec3 normal = optical_normal / thickness;
    vec3 local = transpose(sheet_frame) * normal;
    AdvectedSprayFrames frames = advected_spray_frames(atlas_uv, float(surge_variant()), SURGE_ATLAS_TILES, surge_flow, 1.0);
    BreakerSkin skin = breaker_skin(atlas_uv, frames, thickness, local.y, layer);
    vec3 positive = mix(texture(surge_light_positive, frames.earlier).rgb, texture(surge_light_positive, frames.later).rgb, frames.blend);
    vec3 negative = mix(texture(surge_light_negative, frames.earlier).rgb, texture(surge_light_negative, frames.later).rgb, frames.blend);
    if (surge_side() < 0.0) { float right = positive.x; positive.x = negative.x; negative.x = right; }
    vec3 perturb = sheet_frame * vec3(skin.slope, 0.0);
    normal = normalize(normal + perturb - normal * dot(perturb, normal));
    float cosine = clamp(abs(dot(normal, view_dir)), 0.0, 1.0);
    float fresnel = WATER_FRESNEL_F0 + (1.0 - WATER_FRESNEL_F0) * pow(1.0 - cosine, 5.0);
    // The same water spreads over a longer curtain as the trough exposes the root.
    float liquid = DRAINING_FILM_DEPTH_M / (DRAINING_FILM_DEPTH_M + root_stretch_m);
    float extinction = 1.0 - exp(-1.35 * thickness * liquid / max(0.25, cosine));
    vec3 water = mix(vec3(0.055, 0.19, 0.20), vec3(0.34, 0.54, 0.51), fresnel + 0.28 * (1.0 - extinction));
    return BodySurface(mix(water, vec3(0.85, 0.88, 0.87), skin.foam), normal,
        skin.coverage * liquid * mix(max(fresnel, extinction), 0.89, skin.foam), skin.foam, positive, negative);
}

vec3 breaker_light(vec3 normal, vec3 view_dir, vec3 light_dir, float foam) {
    float diffuse = max(0.0, (dot(normal, light_dir) + 0.24) / 1.24);
    float through = pow(max(0.0, -dot(view_dir, light_dir)), 5.0);
    return vec3(diffuse) + (1.0 - foam) * through * vec3(0.06, 0.23, 0.18);
}

float breaker_reflection(vec3 normal, vec3 view_dir, vec3 light_dir, float foam) {
    vec3 halfway = view_dir + light_dir;
    halfway *= inversesqrt(max(0.0001, dot(halfway, halfway)));
    float ndh = max(0.0, dot(normal, halfway));
    float ndl = max(0.0, dot(normal, light_dir));
    float ndv = max(0.015, dot(normal, view_dir));
    float roughness = mix(0.15, 0.49, foam);
    float alpha2 = pow(roughness, 4.0);
    float denominator = 1.0 + ndh * ndh * (alpha2 - 1.0);
    float ggx = alpha2 / max(1e-5, PI * denominator * denominator);
    float fresnel = WATER_FRESNEL_F0 + (1.0 - WATER_FRESNEL_F0) * pow(1.0 - max(0.0, dot(view_dir, halfway)), 5.0);
    float visibility = 0.5 / max(0.025, mix(2.0 * ndl * ndv, ndl + ndv, roughness * roughness));
    return min(2.8, ggx * visibility * fresnel * ndl) * (1.0 - 0.82 * foam);
}
