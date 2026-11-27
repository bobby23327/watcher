uniform sampler2D surge_body : repeat_disable, filter_linear;

const vec2 BREAKER_DEPTH_M = vec2(1.8, 7.0);
const vec2 BODY_ROOT_BLEND_V = vec2(0.05, 0.23);
const float BODY_ROOT_OVERLAP_M = 0.24;
const float WATER_FRESNEL_F0 = 0.0204;

int mirrored_body_vertex(int index) {
    if (index == 0 || index == BODY_VERTICES - 1) return BODY_VERTICES - 1 - index;
    int station = (index - 1) / BODY_SECTORS;
    return 1 + (BODY_STATIONS - 1 - station) * BODY_SECTORS + (index - 1) % BODY_SECTORS;
}

vec4 body_vertex_texel(int index, float frame_row) {
    vec2 size = vec2(textureSize(surge_body, 0));
    return textureLod(surge_body, (vec2(float(index), frame_row) + 0.5) / size, 0.0);
}

vec3 breaker_lip_displacement(vec4 parcel, vec3 outward) {
    float crown = max(0.0, ATLAS_WATERLINE_V - parcel.y);
    float pose = surge_baked_life(life);
    float stretch = smoothstep(0.11, 0.52, crown) * sin(PI * pose);
    vec3 feature = parcel.xyz * vec3(6.2, 2.4, 1.7) + vec3(seed * 4.1, -pose * 0.9, 0.0);
    float fingers = textureLod(spray_billows, feature, 0.0).g - 0.47;
    float separation = mix(0.62, 2.35, throw_scale) * stretch * fingers;
    return (WORLD_UP + 0.48 * outward) * separation;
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

SprayDrawPose project_water_body(vec3 origin, vec3 outward, float age, int index, mat3 frame, mat4 view, mat4 projection) {
    bool mirror = surge_side() < 0.0;
    if (mirror) index = mirrored_body_vertex(index);
    float row = float(surge_variant()) * (LAST_FRAME + 1.0) + surge_frame_interval(surge_baked_life(life)).x;
    vec4 parcel = body_vertex_texel(index, row);
    vec3 normal = body_vertex_texel(index + BODY_VERTICES, row).rgb * 2.0 - 1.0;
    if (mirror) { parcel.x = 1.0 - parcel.x; normal.x = -normal.x; }
    float depth_m = mix(BREAKER_DEPTH_M.x, BREAKER_DEPTH_M.y, throw_scale);
    vec3 offset = surge_offset(parcel.xy, outward, local_wind(origin), age, life);
    offset += breaker_lip_displacement(parcel, outward);
    vec3 coast = (coast_from_world * vec4(origin + offset + outward * ((parcel.z - 0.5) * depth_m), 1.0)).xyz;
    coast = keep_surge_off_rock(coast);
    vec2 dimensions = surge_dimensions();
    vec2 contact = body_water_contact(coast, parcel.y, coast.y - offset.y, dimensions.y);
    coast.y = contact.x;
    vec3 point = (view * inverse(coast_from_world) * vec4(coast, 1.0)).xyz;
    normal /= vec3(dimensions, depth_m);
    normal.xy -= normal.z * wing_slopes(parcel.xy);
    vec3 optical_normal = normalize(mat3(view) * frame * normal) * (0.12 + 0.88 * parcel.a);
    return SprayDrawPose(projection * vec4(point, 1.0), point, mat3(view) * frame, optical_normal, vec4(coast, contact.y));
}

struct BodySurface { vec3 color; vec3 normal; float opacity; float foam; };

vec3 breaker_entrainment(vec3 coast, float thin, float upward) {
    float height = clamp(spray_contact_or_mist_center.w / (0.57 * surge_dimensions().y), 0.0, 1.0);
    vec3 drift = vec3(seed * 6.1, -life * 0.92, life * 0.23);
    float eddy = texture(spray_billows, coast * vec3(0.18, 0.13, 0.18) + drift).r;
    float curl = texture(spray_billows, coast * 0.46 + 0.56 * eddy + drift).g;
    float aerated = clamp(0.48 * height + 0.26 * thin + 0.26 * max(0.0, upward), 0.0, 1.0);
    return vec3(eddy, curl, aerated);
}

BodySurface breaker_surface(vec3 view_dir) {
    vec3 coast = spray_contact_or_mist_center.xyz;
    vec3 optical_normal = spray_uv_or_mist_radii;
    float thickness = clamp(length(optical_normal), 0.01, 1.0);
    vec3 normal = optical_normal / thickness;
    vec3 local = transpose(sheet_frame) * normal;
    float falling = max(life - surge_apex(surge_variant()).x, 0.0) * spray_duration(SURGE_LEAD, strength, throw_scale, seed);
    // Carry the crest's foam and pores with the falling body.
    coast.y += surge_drop_m(falling);
    vec3 air = breaker_entrainment(coast, 1.0 - thickness, local.y);
    vec2 uv = vec2(coast.x + coast.z * 0.67, coast.y - life * 2.4) * FILAMENT_TILES_PER_M;
    vec4 strand = texture(spray_filaments, uv);
    float foam = smoothstep(0.36, 0.85, 0.38 * air.x + 0.20 * air.y + air.z + 0.29 * strand.r);
    float pores = 0.52 * air.y + 0.48 * strand.r;
    float grazing = 1.0 - clamp(abs(dot(normal, view_dir)), 0.0, 1.0);
    float threshold = mix(-0.15, 0.63, min(1.0, 0.86 * air.z + 0.36 * grazing)) + 0.09 * (1.0 - thickness);
    float aa = clamp(fwidth(pores), 0.025, 0.15);
    float connected = smoothstep(threshold - aa, threshold + aa, pores);
    vec2 slope = (strand.ba - 0.5) * mix(0.38, 0.12, foam);
    vec3 perturb = sheet_frame * vec3(slope, 0.0);
    normal = normalize(normal + perturb - normal * dot(perturb, normal));
    float cosine = clamp(abs(dot(normal, view_dir)), 0.0, 1.0);
    float fresnel = WATER_FRESNEL_F0 + (1.0 - WATER_FRESNEL_F0) * pow(1.0 - cosine, 5.0);
    float extinction = 1.0 - exp(-1.35 * thickness / max(0.25, cosine));
    vec3 water = mix(vec3(0.055, 0.19, 0.20), vec3(0.34, 0.54, 0.51), fresnel + 0.28 * (1.0 - extinction));
    return BodySurface(mix(water, vec3(0.78, 0.86, 0.86), foam), normal,
        connected * mix(max(fresnel, extinction), 0.94, foam), foam);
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
