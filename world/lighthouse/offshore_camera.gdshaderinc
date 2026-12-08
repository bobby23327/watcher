layout(std140, set=1, binding=0) uniform OffshoreView {
	mat4 world_from_clip;
	vec4 eye;          // w selects orthographic rays.
	vec4 lens;         // w is the number of optical faces.
	vec4 axis;         // w is the squall fraction.
	vec4 radiance;     // w is the resolution divisor.
	vec4 pupil;        // Projected UV, reverse depth and angular response.
	vec4 motion;       // yzw: real seconds, blue-noise slice, mean sea level.
	vec4 region;       // Half-open low-resolution texel bounds.
	vec4 signal;       // Projected lantern UV, frontmost room depth and signal radiance.
	vec4 shaft;        // Trace start and pupil padding in metres, rain drift XZ in metres.
} beam;
