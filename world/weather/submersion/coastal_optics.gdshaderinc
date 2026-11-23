uniform vec3 submerged_scatter = vec3(0.055,0.113,0.118);
uniform float submerged_extinction = 0.052;

void shade_submerged_surface(vec3 normal,vec3 ray,vec2 point,float clock,float storm,float range_m,
		inout vec3 albedo,inout vec3 emission,inout vec4 radiance,inout vec4 fog,inout float opacity) {
	// The critical angle of a water–air interface confines the bright sky to Snell's window.
	float incidence = max(0.0,dot(normal,ray));
	float sky_window = smoothstep(0.61,0.83,incidence);
	float ripple = sin(dot(point,vec2(0.83,0.41))-clock*1.7+3.1*normal.x);
	float crosswind = sin(dot(point,vec2(-0.53,1.19))+clock*1.05+2.7*normal.z);
	float ridges = smoothstep(0.10,0.95,ripple*0.60+crosswind*0.40);
	vec3 reflected_water = vec3(0.024,0.103,0.113);
	vec3 transmitted_sky = mix(vec3(0.29,0.50,0.47),vec3(0.12,0.25,0.28),storm);
	albedo = mix(reflected_water,transmitted_sky,sky_window)*(0.76+0.32*ridges);
	emission = vec3(0.002,0.007,0.008)*(0.42+sky_window);
	radiance = vec4(vec3(0.003,0.016,0.022),1.0);
	fog = vec4(submerged_scatter,1.0-exp(-range_m*submerged_extinction));
	opacity = 1.0;
}
