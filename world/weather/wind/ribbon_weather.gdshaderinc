const int WIND_GRID_SIDE = 5;
uniform vec2 ribbon_wind_grid[25];
uniform vec2 ribbon_wind_origin;
uniform float ribbon_wind_cell = 0.0;

vec2 wind_at(vec3 point) {
	if (ribbon_wind_cell <= 0.0) { return air_velocity; }
	vec2 grid = clamp((point.xz - ribbon_wind_origin) / ribbon_wind_cell, vec2(0.0), vec2(float(WIND_GRID_SIDE - 1)));
	ivec2 cell = min(ivec2(grid), ivec2(WIND_GRID_SIDE - 2));
	vec2 weight = grid - vec2(cell);
	int index = cell.y * WIND_GRID_SIDE + cell.x;
	vec2 north = mix(ribbon_wind_grid[index], ribbon_wind_grid[index + 1], weight.x);
	vec2 south = mix(ribbon_wind_grid[index + WIND_GRID_SIDE], ribbon_wind_grid[index + WIND_GRID_SIDE + 1], weight.x);
	return mix(north, south, weight.y);
}
