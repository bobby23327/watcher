const int MIN_RIM_DROPS = 80;
const int MAX_RIM_DROPS = 180;
const int SMALL_RIM_DROPS = 24;
const vec2 RIM_RELEASE_LIFE = vec2(0.12, 0.53);
const vec2 RIM_RADIUS_M = vec2(0.010, 0.055);
const vec2 RIM_FLIGHT_S = vec2(0.44, 1.32);
const float DROP_DRAG_RADIUS_MPS = 0.052;
const float LIP_VELOCITY_INTERVAL_S = 0.08;
const float MAX_INHERITED_SPEED_MPS = 9.0;

struct RimDrop {
    float release;
    float age;
    float duration;
    float radius;
    vec2 spread;
};

RimDrop rim_drop(int id, float burst_seed, float age) {
    float k = float(id) + burst_seed * 67.0;
    float size = hash(k + 3.4);
    float release = mix(RIM_RELEASE_LIFE.x, RIM_RELEASE_LIFE.y, hash(k + 17.3));
    float parent_s = spray_duration(SURGE_LEAD, strength, throw_scale, seed);
    return RimDrop(release, age - release * parent_s, mix(RIM_FLIGHT_S.x, RIM_FLIGHT_S.y, size),
        mix(RIM_RADIUS_M.x, RIM_RADIUS_M.y, size * size) * mix(0.56, 1.0, throw_scale), vec2(hash(k + 4.8), hash(k + 2.1)));
}

vec3 rim_velocity(RimDrop drop, vec3 outward) {
    vec3 tangent = cross(WORLD_UP, outward);
    float side = (drop.spread.x * 2.0 - 1.0) * surge_side();
    vec3 kick = outward * mix(0.9, 4.6, drop.spread.y) + tangent * side * 3.6
        + WORLD_UP * mix(2.1, 6.5, drop.spread.y) * mix(1.0, 0.53, drop.release);
    return kick * mix(0.40, 1.0, throw_scale);
}

vec3 curl_gust(vec3 parcel) {
    return vec3(sin(parcel.z) + cos(parcel.y), sin(parcel.x) + cos(parcel.z), sin(parcel.y) + cos(parcel.x));
}

vec3 drop_billboard(vec2 uv, mat3 frame, vec3 velocity, float radius) {
    vec2 projected = vec2(dot(velocity, frame[0]), dot(velocity, frame[1]));
    float speed = length(projected);
    vec2 along = speed > 0.001 ? projected / speed : vec2(0.0, 1.0);
    float exposure = min(speed * DROPLET_SHUTTER_S, DROPLET_TRAIL_M.y);
    vec2 plane = vec2(along.y, -along.x) * ((uv.x - 0.5) * 2.0 * radius)
        + along * ((0.5 - uv.y) * (2.0 * radius + exposure));
    return frame[0] * plane.x + frame[1] * plane.y;
}

vec3 launch_lip(float across, float progress, float parent_s, vec3 outward, vec3 wind) {
    vec2 lip = wing_lip_uv(baked_lip_uv(across, progress), progress);
    return surge_offset(lip, outward, wind, progress * parent_s, progress);
}

vec3 rim_position(RimDrop drop, vec3 origin, vec3 outward, vec3 wind, mat3 frame, vec2 uv) {
    float parent_s = spray_duration(SURGE_LEAD, strength, throw_scale, seed);
    vec3 launch = launch_lip(drop.spread.x, drop.release, parent_s, outward, wind);
    float before = drop.release - LIP_VELOCITY_INTERVAL_S / parent_s;
    vec3 prior = launch_lip(drop.spread.x, before, parent_s, outward, wind);
    vec3 inherited = (launch - prior) / LIP_VELOCITY_INTERVAL_S;
    vec3 velocity = rim_velocity(drop, outward) + inherited * min(1.0, MAX_INHERITED_SPEED_MPS / max(length(inherited), 0.01));
    float drag = DROP_DRAG_RADIUS_MPS / drop.radius;
    vec3 terminal = seaward_wind(wind, outward) + curl_gust(launch * 0.7 + seed * TAU) - WORLD_UP * (GRAVITY_MPS2 / drag);
    vec3 current = mix(terminal, velocity, exp(-drag * drop.age));
    return origin + launch + flight(velocity, terminal, drag, drop.age) + drop_billboard(uv, frame, current, drop.radius);
}

SprayDrawPose project_rim_drop(vec3 origin, vec3 outward, float age, int id, float burst_seed, vec2 uv,
        mat3 frame, mat4 view, mat4 projection) {
    RimDrop drop = rim_drop(id, burst_seed, age);
    float count = mix(float(SMALL_RIM_DROPS), float(MIN_RIM_DROPS), strength)
        + float(MAX_RIM_DROPS - MIN_RIM_DROPS) * strength * throw_scale;
    if (float(id) >= count || drop.age <= 0.0 || drop.age >= drop.duration)
        return SprayDrawPose(CULLED_SPRAY_POSITION, vec3(0.0), mat3(1.0), vec3(0.0), vec4(0.0));
    vec3 world = rim_position(drop, origin, outward, local_wind(origin), frame, uv);
    vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
    float clearance = coast.y - u_TideLevel;
    if (clearance < FULL_CONTACT_HEIGHT_M) clearance = coast.y - spray_water_height(coast.xz);
    vec3 point = (view * vec4(world, 1.0)).xyz;
    float progress = drop.age / drop.duration;
    float alpha = smoothstep(0.0, 0.09, progress) * (1.0 - smoothstep(0.68, 1.0, progress));
    return SprayDrawPose(projection * vec4(point, 1.0), point, mat3(view) * frame, vec3(uv, alpha), vec4(coast, clearance));
}
