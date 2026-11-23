shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled, fog_disabled;
uniform vec4 beam_color : source_color = vec4(1.0,0.79,0.43,1.0);
uniform vec2 marine_air = vec2(0.0);
varying float distance_along_beam;
varying vec3 axis_in_view;
varying vec3 radial_in_view;
varying vec3 marine_position;

void vertex() {
    distance_along_beam = -VERTEX.z;
    axis_in_view = normalize((MODELVIEW_MATRIX*vec4(0.0,0.0,-1.0,0.0)).xyz);
    radial_in_view = (MODELVIEW_MATRIX*vec4(normalize(VERTEX.xy),0.0,0.0)).xyz;
    marine_position = (MODEL_MATRIX*vec4(VERTEX,1.0)).xyz;
}

void fragment() {
    float squall = marine_air.x;
    float calm = marine_air.y;
    float run = distance_along_beam;
    vec3 sight = normalize(VIEW);
    float transverse = max(0.16,length(cross(sight,normalize(axis_in_view))));
    float chord = clamp(abs(dot(normalize(radial_in_view),sight))/transverse,0.0,1.0);
    float edge = 0.68*pow(chord,4.8)+0.32*pow(chord,1.6);
    float reach = mix(185.0,137.0,squall)+calm*45.0;
    float falloff = exp(-run/reach) / (1.0+run*0.017);
    float eddies = sin(dot(marine_position,vec3(0.17,0.37,0.08))-TIME*0.9);
    eddies += 0.48*sin(dot(marine_position,vec3(-0.24,0.61,0.13))+TIME*0.74+1.1);
    float veil = 1.0+squall*0.17*eddies;
    float strength = 0.12+0.63*squall+0.20*calm;
    vec3 tint = pow(beam_color.rgb,vec3(1.15+0.86*squall));
    ALBEDO = tint*strength;
    ALPHA = edge*falloff*veil*smoothstep(0.72,2.3,run);
}
