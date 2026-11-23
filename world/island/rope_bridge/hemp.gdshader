shader_type spatial;
uniform vec4 hemp : source_color = vec4(0.34,0.28,0.19,1);
uniform vec4 salt : source_color = vec4(0.67,0.61,0.49,1);
varying float segment_metres;
void vertex(){
    segment_metres=INSTANCE_CUSTOM.r*4.0;
    float braid=TAU*(UV.x*3.0+UV.y*segment_metres*3.0);
    VERTEX.xz*=0.89+0.11*cos(braid);
}
void fragment(){
    float spiral=TAU*(UV.x*3.0+UV.y*segment_metres*3.0);
    float lay=sin(spiral);
    float thread=sin(spiral*6.0+UV.x*TAU)*0.5+0.5;
    float dry=0.34+0.24*lay+0.11*thread;
    ALBEDO=mix(hemp.rgb,salt.rgb,dry)*(0.57+0.43*smoothstep(-0.90,0.28,lay));
    NORMAL=normalize(NORMAL+TANGENT*(0.24*cos(spiral))+BINORMAL*(0.08*cos(spiral)));
    ROUGHNESS=0.87;
}
