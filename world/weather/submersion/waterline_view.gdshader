shader_type canvas_item;
render_mode unshaded;

uniform sampler2D water_view : repeat_disable, filter_linear;
uniform vec4 corner_depth_m;

void fragment() {
	float depth = mix(mix(corner_depth_m.x, corner_depth_m.y, UV.x), mix(corner_depth_m.z, corner_depth_m.w, UV.x), UV.y);
	// The lens focuses on the coast. The contact edge stays soft across resolutions and camera rolls.
	float depth_per_pixel = length(vec2(dFdx(depth), dFdy(depth)));
	float half_width = max(0.00005, depth_per_pixel * max(1.0, 0.012 / SCREEN_PIXEL_SIZE.y));
	float wet = smoothstep(-half_width, half_width, depth);
	if (wet == 0.0) discard;
	COLOR = vec4(texture(water_view, UV).rgb, wet);
}
