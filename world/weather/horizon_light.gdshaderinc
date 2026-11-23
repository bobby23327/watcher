float sunset_direction(vec3 sightline) {
	return pow(max(0.0,dot(normalize(vec3(-0.73,0.025,-0.68)),sightline)),2.7);
}

vec3 horizon_light(vec3 sightline,float squall_amount,float anomaly_amount) {
	vec3 dusk = mix(vec3(0.25,0.30,0.37),vec3(1.12,0.43,0.16),sunset_direction(sightline));
	return mix(mix(dusk,vec3(0.105,0.134,0.16),squall_amount),vec3(0.19,0.22,0.25),anomaly_amount);
}
