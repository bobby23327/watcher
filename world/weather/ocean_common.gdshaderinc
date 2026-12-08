#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_far_sea.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_visibility.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/voyage/obstacles/surface/voyage_structure_reflection.gdshaderinc"
#include "res://world/weather/sky_diffuse_irradiance.gdshaderinc"
#define FFT_RESOLVED_SURFACE
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/ocean_tiles.gdshaderinc"
#include "res://world/weather/ocean_grid_visibility.gdshaderinc"
#include "res://world/weather/sea_slope_variation.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#define LOCAL_WATER_SCATTER
varying vec4 world_surface_and_sky;
#define world_surface world_surface_and_sky.xyz
#define wave_sky_visibility world_surface_and_sky.w
#include "res://world/weather/launch_water_lighting.gdshaderinc"
#include "res://world/weather/sea_cloud_light.gdshaderinc"
#include "res://world/weather/sea_rain_impact.gdshaderinc"
#include "res://world/weather/wind_sea_face.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
uniform vec4 beacon_lens = vec4(0.0);
uniform vec4 beacon_axis = vec4(0.0);
uniform vec4 beacon_radiance = vec4(0.0);
uniform float whitecap_strength : hint_range(0.0,2.0) = 1.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
uniform vec4 ripple_headings = vec4(0.8105, -0.5858, 0.8105, -0.5858);
uniform float ripple_blend = 1.0;
uniform float ripple_gain = 1.0;
uniform float sea_wind_speed_mps = FULL_RIPPLE_WIND_MPS;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
varying vec4 water_position_and_sun;
#define water_position water_position_and_sun.xyz
#define wave_sun_visibility water_position_and_sun.w
varying vec4 mesh_slopes;
varying vec4 mesh_inverse_map;
varying vec4 mesh_crests;
varying vec4 mesh_short; // Short-band slope and height, followed by the combined crest curvature.
varying vec4 hill_projection;
varying vec4 face_wave; // Short-band slope, normalized crest height and crest compression.

#define short_wave_slope face_wave.xy
#define shaded_crest_height face_wave.z
#define crest_compression face_wave.w
#define crest_height mesh_crests.x
#define local_crest_m mesh_crests.y
#define crossed_ridge_air mesh_crests.w
varying vec4 mesh_orbit;
#define orbital_sweep mesh_orbit.xy
varying vec4 hill_orbit_response;
varying vec4 drift_and_exposure;
#define foam_drift drift_and_exposure.xy
#define ripple_exposure drift_and_exposure.zw
varying vec4 inverse_surface_map;
varying vec4 offshore_slope_amplitudes;
varying vec4 hill_face;
#include "res://world/weather/hills/ocean_hill_mesh_tangents.gdshaderinc"

const vec3 FOAM_STRAND_ALBEDO = vec3(0.86, 0.89, 0.92);
const vec3 SUBMERGED_FOAM_ALBEDO = vec3(0.42, 0.47, 0.51);
const float RESIDUAL_BUBBLE_DEPTH_M = 0.085;
const vec2 PRIMARY_WEB_DRIFT_MPS = vec2(0.105, -0.024);
const vec2 FOAM_WEB_UV_PER_M = vec2(0.139, 0.201);
const float FOAM_GRAIN_SCALE = 3.71;
const vec2 WHITECAP_FILTER_RANGE_M = vec2(65.0, 125.0);
const vec2 WHITECAP_FILTER_FOOTPRINT_M = vec2(0.35, 1.2);
// The fitted curve preserves the mean coverage of the resolved noise, web and grain textures.
const vec3 WHITECAP_MEAN_COEFFICIENTS = vec3(0.12184, 0.04280, 0.42729);
const vec3 CORE_MEAN_COEFFICIENTS = vec3(0.00041, -0.01008, 0.57240);
const float MIN_VISIBLE_FOAM_FILM = 0.001;
const float THICK_FOAM_ROUGHNESS = 0.76;
const vec4 CREST_CURVATURE_BAND_WEIGHT = vec4(1.0, 1.0, 0.50, 0.12);
// Preserve crisp short-wave chop and ripples across wave flanks so swells do not read as smooth clay.
const vec4 OPTICAL_FAIR_BAND_SLOPE = vec4(1.0, 0.98, 0.80, 0.48);
const vec4 OPTICAL_SQUALL_BAND_SLOPE = vec4(1.0, 1.0, 0.96, 0.72);
const vec2 OPTICAL_SHORT_MESH_BAND_WEIGHTS = vec2(0.72, 0.28);
const float MIN_GRAZING_NORMAL_COSINE = 0.05;
const float MIN_REFLECTION_SKY_Y = 0.004;
#include "res://world/weather/offshore_fft_optics.gdshaderinc"

#include "res://world/weather/offshore_foam_film.gdshaderinc"
uniform sampler2D whitecap_breakup : repeat_enable, filter_linear_mipmap_anisotropic;
#include "res://world/voyage/obstacles/surface/voyage_structure_contact.gdshaderinc"
#include "res://world/weather/whirlpool/whirlpool_optics.gdshaderinc"
#include "res://world/weather/rogue_wave/rogue_wave_optics.gdshaderinc"
#include "res://world/weather/ring_wave/ring_wave_optics.gdshaderinc"
#include "res://world/weather/bioluminescence_optics.gdshaderinc"
