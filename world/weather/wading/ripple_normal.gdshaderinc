uniform sampler2D wading_height : repeat_enable, filter_linear;
uniform vec4 wading_window; // xy is the lower corner in sea-local meters, z is its width, w is cell size.

vec3 wading_face(vec3 normal, vec2 sea_xz, bool upper_face) {
    vec2 position = sea_xz - wading_window.xy;
    vec2 edges = min(position, wading_window.z - position);
    float margin = min(edges.x, edges.y);
    float cell = wading_window.w;
    // Keep all four bilinear footprints inside the current world window at the torus seam.
    if (!upper_face || cell <= 0.0 || margin <= 2.0 * cell) return normal;
    vec2 uv = sea_xz / wading_window.z;
    vec2 du = vec2(cell / wading_window.z, 0.0);
    float dx = textureLod(wading_height, uv + du, 0.0).r - textureLod(wading_height, uv - du, 0.0).r;
    float dz = textureLod(wading_height, uv + du.yx, 0.0).r - textureLod(wading_height, uv - du.yx, 0.0).r;
    const float METRES_PER_MM = 0.001;
    float gain = METRES_PER_MM * smoothstep(2.0 * cell, 1.0, margin) / (2.0 * cell);
    return normalize(normal - vec3(dx, 0.0, dz) * (gain * normal.y));
}
