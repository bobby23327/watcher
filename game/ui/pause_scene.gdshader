shader_type canvas_item;
render_mode unshaded, blend_mix;

global uniform float u_ui_paper_white;

uniform sampler2D sharp_frame : filter_linear, repeat_disable;
uniform sampler2D mist_frame : filter_linear, repeat_disable;
uniform bool has_frame = true;
uniform float reveal_progress : hint_range(0.0, 1.0) = 1.0;
uniform float reading_mode : hint_range(0.0, 1.0) = 0.0;
uniform float mist_lift : hint_range(0.0, 1.0) = 1.0;

// Cool frosted sea mist palette (sRGB authored) to give dark deep-sea ink silhouettes crisp contrast.
uniform vec4 frost_veil : source_color = vec4(0.32, 0.44, 0.52, 1.0);
uniform vec4 fallback_top : source_color = vec4(0.16, 0.25, 0.31, 1.0);
uniform vec4 fallback_bottom : source_color = vec4(0.08, 0.14, 0.19, 1.0);

void fragment() {
	vec3 base_rgb;
	if (has_frame) {
		vec2 raster = vec2(textureSize(sharp_frame, 0));
		float aspect = raster.x / max(raster.y, 1.0);
		float screen_aspect = SCREEN_PIXEL_SIZE.y / max(SCREEN_PIXEL_SIZE.x, 1e-6);
		vec2 cover = min(vec2(screen_aspect / aspect, aspect / screen_aspect), vec2(1.0));
		vec2 uv = (UV - 0.5) * cover + 0.5;
		vec3 sharp = texture(sharp_frame, uv).rgb;
		vec3 mist = texture(mist_frame, uv).rgb;
		// Keep frozen sea soft and frosted so floating dark ink cards stand out dramatically.
		float blur_mix = mix(0.76, 0.90, reading_mode);
		base_rgb = mix(sharp, mist, blur_mix);
		float luma = dot(base_rgb, vec3(0.2126, 0.7152, 0.0722));
		// Desaturate slightly and stabilize dark storm nights into a legible cool frosted stage.
		vec3 desaturated = mix(base_rgb, vec3(luma), 0.34);
		float night_boost = (1.0 - smoothstep(0.04, 0.34, luma)) * 0.46;
		vec3 frosted = mix(desaturated, frost_veil.rgb * max(0.0, u_ui_paper_white), (0.20 + night_boost) * mist_lift);
		// Soften extreme sunlit specular glare behind UI while preserving coastal atmosphere.
		frosted = frosted / (1.0 + max(0.0, luma - 0.55) * 0.85);
		base_rgb = frosted;
	} else {
		float v = clamp(UV.y, 0.0, 1.0);
		base_rgb = mix(fallback_top.rgb, fallback_bottom.rgb, v) * max(0.0, u_ui_paper_white);
	}

	vec2 centered = (UV - 0.5) * 2.0;
	float radial = length(centered * vec2(0.86, 1.0));
	float vignette = 1.0 - smoothstep(0.55, 1.38, radial) * 0.28;
	vec3 final_rgb = base_rgb * vignette;
	float alpha = has_frame ? mix(0.0, 1.0, smoothstep(0.0, 1.0, reveal_progress)) : reveal_progress;
	COLOR = vec4(final_rgb, alpha);
}
