#ifndef COAST_FRAME
#define COAST_FRAME
uniform mat4 coast_from_world = mat4(1.0);

vec2 coastal_horizontal_direction(vec3 world_direction) {
	return (mat3(coast_from_world) * world_direction).xz;
}
#endif
