#include "res://world/weather/flow_sampling.gdshaderinc"

uniform sampler2D lens_flow : repeat_disable, filter_linear;
uniform sampler2D water_detail : repeat_enable, filter_linear_mipmap;
uniform float film_time;
const float FLOW_CYCLE_SECONDS = 2.0;
const vec2 DETAIL_TILES_PER_HEIGHT = vec2(2.3, 1.35);

vec2 film_ripples(vec2 position_h, vec3 flow) {
    vec2 velocity = flow.rg / max(flow.b, 0.000001);
    vec2 travel = velocity * DETAIL_TILES_PER_HEIGHT * FLOW_CYCLE_SECONDS;
    vec2 slope = sample_flowing_detail(water_detail, position_h * DETAIL_TILES_PER_HEIGHT,
        travel, film_time / FLOW_CYCLE_SECONDS).rg - 0.5;
    return slope * smoothstep(0.0, 0.04, length(velocity)) * smoothstep(0.0, 0.25, flow.b);
}
