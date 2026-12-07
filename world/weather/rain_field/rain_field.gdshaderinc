#ifndef WATCHER_RAIN_FIELD
#define WATCHER_RAIN_FIELD

#include "res://world/weather/rain_field/rain_field_math.gdshaderinc"
#include "res://world/weather/rain_waterline.gdshaderinc"

uniform bool rain_field_enabled = false;
uniform float rain_field_background = 0.0;
uniform int rain_field_cell_count = 0;
uniform vec4 rain_field_cells[25];
uniform vec4 rain_field_front = vec4(0.0);
uniform vec4 rain_field_front_phase = vec4(0.0);
uniform vec4 rain_field_whiteout = vec4(0.0);
uniform int rain_field_influence_count = 0;
uniform sampler2D rain_field_influences : hint_default_black, repeat_disable, filter_nearest;

const int RF_CELL_STRIDE = 5;
const float RF_SHOWER = 1.0;
const float RF_INFLUENCE_AT_LEAST = 0.0;
const float RF_KILOMETRES_PER_METRE = 0.001;

vec2 rf_hp_section(vec2 offset, vec4 frame, float height) {
    float drop = rf_hp_drop(height);
    return vec2(rf_hp_along(offset.x, offset.y, frame.x, frame.y, frame.z, frame.w, drop),
        rf_hp_cross(offset.x, offset.y, frame.x, frame.y, frame.z, frame.w, drop));
}

float rf_lobe(vec2 point, vec4 lobe) {
    return rf_hp_lobe(point.x, point.y, lobe.x, lobe.y, lobe.z, lobe.w);
}

float rf_cell_rate(int first, vec3 point_m) {
    vec4 cell = rain_field_cells[first];
    vec4 frame = rain_field_cells[first + 1];
    vec2 offset = point_m.xz - cell.xy;
    if (cell.w == RF_SHOWER) return rf_shower(offset.x, offset.y, point_m.y, frame.z, frame.w, cell.z);
    if (point_m.y >= rf_hp_top()) return 0.0;
    vec2 q = rf_hp_section(offset, frame, point_m.y);
    float lobes = max(rf_lobe(q, rain_field_cells[first + 2]),
        max(rf_lobe(q, rain_field_cells[first + 3]), rf_lobe(q, rain_field_cells[first + 4])));
    return rf_hp_rate(point_m.y, lobes, cell.z);
}

float rf_front_rate(vec2 point_m) {
    if (rain_field_front.w <= 0.0) return 0.0;
    vec2 axis = rain_field_front.xy;
    float normal = rf_axis(point_m.x, point_m.y, axis.x, axis.y);
    float along = rf_axis(point_m.x, point_m.y, -axis.y, axis.x) * RF_KILOMETRES_PER_METRE;
    vec4 phase = rain_field_front_phase;
    return rf_wall_rate(rain_field_front.z - normal, normal, along, rain_field_front.w, phase.x, phase.y, phase.z, phase.w);
}

vec4 rf_influence_texel(int index, int entry) {
    int width = textureSize(rain_field_influences, 0).x;
    int texel = index * 2 + entry;
    return texelFetch(rain_field_influences, ivec2(texel % width, texel / width), 0);
}

float rf_apply_overlays(float rate, vec2 point) {
    for (int i = 0; i < rain_field_influence_count; i++) {
        vec4 area = rf_influence_texel(i, 0);
        vec2 delta = point - area.xy;
        float full_weight = rf_influence_weight(dot(delta, delta), area.z, area.w, 1.0);
        if (full_weight > 0.0) {
            vec4 overlay = rf_influence_texel(i, 1);
            rate = rf_apply_influence(rate, overlay.x, full_weight * overlay.y, overlay.z == RF_INFLUENCE_AT_LEAST);
        }
    }
    return rate;
}

bool rain_field_has_rain() {
    return rain_field_background > 0.0 || rain_field_cell_count > 0 ||
        rain_field_front.w > 0.0 || rain_field_influence_count > 0;
}

float rain_field_rate(vec3 point_m) {
    float rate = rain_field_background;
    for (int i = 0; i < rain_field_cell_count; i++) rate = max(rate, rf_cell_rate(i * RF_CELL_STRIDE, point_m));
    rate = max(rate, rf_front_rate(point_m.xz));
    return clamp(rf_apply_overlays(rate, point_m.xz), 0.0, 100.0);
}

float rain_field_extinction(vec3 point_m) {
    if (point_m.y < rain_sea_level_m) return 0.0;
    float rate = rain_field_rate(point_m);
    vec3 from_pulse = point_m - rain_field_whiteout.xyz;
    return rf_extinction(rate, point_m.y) + rf_whiteout_extinction(rate, dot(from_pulse, from_pulse), rain_field_whiteout.w);
}

vec2 rf_clip_axis(vec2 span, float origin, float direction, float low, float high) {
    const float parallel_ray = 0.000001;
    if (abs(direction) < parallel_ray) return origin >= low && origin <= high ? span : vec2(1.0, 0.0);
    vec2 t = (vec2(low, high) - origin) / direction;
    return vec2(max(span.x, min(t.x, t.y)), min(span.y, max(t.x, t.y)));
}

vec2 rf_clip_horizontal(vec2 span, vec2 origin, vec2 direction, vec2 extent) {
    span = rf_clip_axis(span, origin.x, direction.x, -extent.x, extent.x);
    return rf_clip_axis(span, origin.y, direction.y, -extent.y, extent.y);
}

vec2 rf_merge_span(vec2 a, vec2 b) {
    if (b.y <= b.x) return a;
    if (a.y <= a.x) return b;
    return vec2(min(a.x, b.x), max(a.y, b.y));
}

vec2 rf_cell_column_span(vec2 span, vec3 origin, vec3 direction, int first, bool tilted) {
    if (span.y <= span.x) return span;
    vec4 cell = rain_field_cells[first];
    vec4 frame = rain_field_cells[first + 1];
    vec2 offset = origin.xz - cell.xy;
    float height = tilted ? origin.y : 0.0;
    float vertical = tilted ? direction.y : 0.0;
    if (cell.w == RF_SHOWER) {
        return rf_clip_horizontal(span, offset - frame.zw * (rf_shower_base() - height),
            direction.xz + frame.zw * vertical, vec2(rf_shower_edge()));
    }
    vec2 tilt_bias = vec2(rf_axis(frame.z, frame.w, frame.x, frame.y) + 0.55,
        rf_axis(frame.z, frame.w, -frame.y, frame.x) - 0.16);
    vec2 q = rf_hp_section(offset, frame, height) + min(0.0, height) * tilt_bias;
    vec2 heading = vec2(rf_axis(direction.x, direction.z, frame.x, frame.y),
        rf_axis(direction.x, direction.z, -frame.y, frame.x)) + vertical * tilt_bias;
    vec2 result = vec2(span.y, span.x);
    for (int i = 2; i < RF_CELL_STRIDE; i++) {
        vec4 lobe = rain_field_cells[first + i];
        result = rf_merge_span(result, rf_clip_horizontal(span, q - lobe.xy, heading, lobe.zw));
    }
    return result;
}

vec2 rf_cell_span(vec2 span, vec3 origin, vec3 direction, int first) {
    float top = rain_field_cells[first].w == RF_SHOWER ? rf_shower_base() : rf_hp_top();
    vec2 above = rf_clip_axis(span, origin.y, direction.y, max(rain_sea_level_m, 0.0), top);
    vec2 result = rf_cell_column_span(above, origin, direction, first, true);
    // The field holds its ground footprint below datum at low tide.
    if (rain_sea_level_m < 0.0) {
        vec2 below = rf_clip_axis(span, origin.y, direction.y, rain_sea_level_m, 0.0);
        result = rf_merge_span(result, rf_cell_column_span(below, origin, direction, first, false));
    }
    return result;
}

vec2 rf_front_span(vec2 span, vec2 origin, vec2 direction) {
    float entrance = rf_wall_rain_start() - rf_wall_bend_reach();
    float depth = rain_field_front.z - dot(rain_field_front.xy, origin);
    float approach = -dot(rain_field_front.xy, direction);
    if (abs(approach) < 0.000001) return depth >= entrance ? span : vec2(1.0, 0.0);
    float entry = (entrance - depth) / approach;
    if (approach > 0.0) return vec2(max(span.x, entry), span.y);
    return vec2(span.x, min(span.y, entry));
}

vec2 rf_overlay_span(vec2 air, vec3 origin_m, vec3 direction, vec2 result) {
    for (int i = 0; i < rain_field_influence_count; i++) {
        if (rf_influence_texel(i, 1).x <= 0.0) continue;
        vec4 area = rf_influence_texel(i, 0);
        if (area.z == 0.0) return air;
        result = rf_merge_span(result, rf_clip_horizontal(air, origin_m.xz - area.xy, direction.xz, vec2(area.z)));
    }
    return result;
}

vec2 rain_field_trace_span(vec3 origin_m, vec3 direction, float start_m, float end_m) {
    vec2 air = rf_clip_axis(vec2(start_m, end_m), origin_m.y, direction.y, rain_sea_level_m, rf_optical_top());
    if (air.y <= air.x || rain_field_background > 0.0) return air;
    vec2 result = vec2(air.y, air.x);
    if (rain_field_front.w > 0.0)
        result = rf_merge_span(result, rf_front_span(air, origin_m.xz, direction.xz));
    for (int i = 0; i < rain_field_cell_count; i++)
        result = rf_merge_span(result, rf_cell_span(air, origin_m, direction, i * RF_CELL_STRIDE));
    return rf_overlay_span(air, origin_m, direction, result);
}

#endif
