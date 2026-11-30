// Fixed slots keep multi-surface imported meshes and the coastal wind uniforms compatible.
instance uniform vec2 rain_ground : instance_index(10) = vec2(0.0);
instance uniform vec4 rain_walls : instance_index(11) = vec4(0.0);
varying vec3 rain_face;

float surface_moisture(vec3 face, float ground) {
    vec3 n = normalize(face);
    vec4 sides = max(vec4(n.x, -n.x, n.z, -n.z), vec4(0.0));
    return clamp((ground * max(n.y, 0.0) + dot(rain_walls, sides))
        / max(abs(n.x) + abs(n.y) + abs(n.z), 0.001), 0.0, 1.0);
}

float surface_moisture(vec3 face) {
    return surface_moisture(face, rain_ground.x);
}

float rain_surface_pool(float pool, float recess, float upward) {
    return pool * smoothstep(0.75 - pool * 0.35, 0.88, recess) * smoothstep(0.73, 0.98, upward);
}

// Low spots appear first and retain their highlight as the surrounding patch dries.
void rain_finish(float moisture, float recess, float absorbency, inout vec3 pigment, inout float roughness) {
    float damp = smoothstep(0.0, 0.62, moisture * (0.70 + 0.60 * recess));
    float film = smoothstep(0.35, 0.96, moisture * (0.54 + recess));
    pigment *= 1.0 - damp * absorbency;
    roughness = mix(roughness, min(roughness, 0.10 + absorbency * 0.23), film);
}
