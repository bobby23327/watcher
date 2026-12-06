#ifndef WATCHER_OFFSHORE_FLOAT_SURFACE
#define WATCHER_OFFSHORE_FLOAT_SURFACE
#include "res://world/weather/swell_dynamics.gdshaderinc"
#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/hills/ocean_hill_coupling.gdshaderinc"
#include "res://world/weather/offshore_rise_surface.gdshaderinc"

uniform mat4 offshore_float_coast_from_world;
uniform float offshore_float_level = 0.0;

// Offshore floats use the same FFT swell and hill height as their CPU presentation.
float offshore_float_height(vec2 engine_xz) {
	vec2 source = (offshore_float_coast_from_world * vec4(engine_xz.x, 0.0, engine_xz.y, 1.0)).xz;
	vec4 hill = ocean_hill_sample(source);
	float base_height = offshore_float_level + voyage_offshore_rise_height(source) + hill.x;
	if (hill_macro_only()) return base_height;
	vec3 swell;
	vec2 slope;
	mat2 mapping;
	sample_fft_swell(source, 0.0, 0.0, fft_sea_gains.x, fft_snapshot_timing.x, vec3(1.0), false, swell, slope, mapping);
	if (!hill_surface_active) return base_height + swell.y;
	HillWaveFrame frame = hill_wave_frame(hill, hill_wave_control_mask(source));
	return base_height + swell.y * frame.amplitude * frame.vertical.y;
}
#endif
