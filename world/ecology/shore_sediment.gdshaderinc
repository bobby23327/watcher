#include "res://world/ecology/shore_fields.gdshaderinc"

void grade_sediment(vec3 p, vec3 face, float pit, float grain, inout vec3 color, inout float rough) {
    vec4 climate = coast_climate(p.xz);
    float shore = abs((climate.b - 0.5) * 2.0 * SIGNED_SHORE_RANGE_M);
    float talus = coast_deposits(p.xz).r * (1.0 - smoothstep(7.0, 20.0, shore));
    talus *= clamp(0.66 + 1.2 * (1.0 - face.y), 0.0, 1.0);
    vec2 gravel = p.xz * 20.0;
    float resolved = 1.0 - smoothstep(0.02, 0.09, length(fwidth(p)));
    float chips = mix(0.33, smoothstep(0.36, 0.92, sin(gravel.x + sin(gravel.y)) * sin(gravel.y * 1.7)), resolved);
    color = mix(color, mix(vec3(0.057, 0.046, 0.038), vec3(0.47, 0.44, 0.36), chips), talus);
    float mud = pit * smoothstep(0.54, 0.93, face.y);
    color = mix(color, mix(vec3(0.042, 0.048, 0.037), vec3(0.11, 0.124, 0.119), chips), mud * 0.88);
    float wrack = wrack_cover(p, climate);
    color = mix(color, vec3(0.051, 0.041, 0.022), wrack * (0.68 + 0.32 * grain));
    rough = mix(mix(rough, 0.84, talus), 0.31, max(mud, wrack));
}
