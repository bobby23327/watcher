uniform sampler2D precipitation_depth : hint_default_black, repeat_disable, filter_nearest;
uniform mat4 rain_view;
uniform vec3 rain_capture = vec3(0.0); // Inverse width, far plane and inverse depth span.

float precipitation_exposure(vec3 world) {
    if (rain_capture.x <= 0.0) return 1.0;
    vec3 point = (rain_view * vec4(world, 1.0)).xyz;
    vec2 uv = vec2(point.x, -point.y) * rain_capture.x + 0.5;
    if (any(lessThan(uv, vec2(0))) || any(greaterThanEqual(uv, vec2(1)))) return 1.0;
    float depth = (rain_capture.y + point.z) * rain_capture.z;
    if (depth < 0.0 || depth > 1.0) return 1.0;
    float blocker = textureLod(precipitation_depth, uv, 0.0).r;
    return smoothstep(-0.20, -0.06, (depth - blocker) / rain_capture.z);
}
