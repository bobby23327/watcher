shader_type spatial;
#define WATCH_STATION
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/island/materials/stone_reflection.gdshaderinc"
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
uniform float u_TideLevel = 0.0;
#include "res://prototypes/twin_review/erosion/limestone_surface.gdshaderinc"
