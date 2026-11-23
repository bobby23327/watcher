uniform mat4 world_to_shelter = mat4(1.0);
uniform vec2 shelter_envelope = vec2(0.0);

float exposed_rain(vec3 world) {
    vec3 local = (world_to_shelter * vec4(world, 1.0)).xyz;
    float radius = shelter_envelope.x;
    float inside = (1.0 - smoothstep(radius - 0.08, radius + 0.08, length(local.xz)))
        * step(-0.1, local.y) * (1.0 - smoothstep(shelter_envelope.y, shelter_envelope.y + 0.2, local.y));
    return 1.0 - step(0.01, radius) * inside;
}
