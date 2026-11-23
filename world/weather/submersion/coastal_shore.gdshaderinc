uniform vec2 satellite_shore_center = vec2(-48.0,36.0);
uniform vec2 satellite_shore_radii = vec2(15.2,11.1);
uniform vec2 sandy_shore_center = vec2(-10.0,22.0);
uniform vec2 sandy_shore_radii = vec2(13.0,12.0);

const vec2 BEACH_SURVEY[11] = {
	vec2(-11.0,0.0),vec2(-9.0,2.7),vec2(-7.0,7.95),vec2(-4.0,11.25),vec2(0.0,12.75),
	vec2(4.0,11.18),vec2(7.0,8.78),vec2(10.0,5.10),vec2(11.0,4.43),vec2(12.0,-7.0),vec2(-11.0,-7.0)
};

float sandbank_distance(vec2 point) {
	vec2 local = (point-sandy_shore_center)*vec2(13.0,12.0)/sandy_shore_radii;
	float bounds = max(abs(local.x)-12.0,abs(local.y-2.8)-10.0);
	if (bounds > 18.0) return bounds;
	float closest = 10000.0;
	bool inside = false;
	vec2 prior = BEACH_SURVEY[10];
	for (int i=0;i<11;i++) {
		vec2 next = BEACH_SURVEY[i];
		vec2 edge = next-prior;
		vec2 delta = local-prior;
		float along = clamp(dot(delta,edge)/dot(edge,edge),0.0,1.0);
		closest = min(closest,length(delta-edge*along));
		if ((prior.y>local.y)!=(next.y>local.y) && local.x<prior.x+edge.x*delta.y/edge.y) inside = !inside;
		prior = next;
	}
	return inside ? -closest : closest;
}

float expanded_coast_distance(vec2 point,float main_shore) {
	vec2 satellite = (point-satellite_shore_center)/satellite_shore_radii;
	float angle = atan(satellite.y,satellite.x);
	float edge = 1.0+0.092*cos(3.0*angle+1.24)+0.064*sin(5.0*angle-0.53)+0.035*cos(9.0*angle);
	float satellite_shore = (length(satellite)-edge)*min(satellite_shore_radii.x,satellite_shore_radii.y);
	float beach = sandbank_distance(point);
	return min(main_shore,min(satellite_shore,beach));
}
