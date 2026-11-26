shader_type spatial;
render_mode cull_disabled;
uniform sampler2D node_positions : filter_nearest, repeat_disable;
uniform bool solving = false;
varying float kind;
varying float section;

vec3 edge(int column, int row, int side) {
    return texelFetch(node_positions, ivec2(clamp(column,0,15)+16*side, 2*row), 0).xyz;
}
vec3 center(int column, int row) {
    return 0.5*(edge(column,row,0)+edge(column,row,1));
}
void vertex() {
    kind = UV2.y;
    section = UV.x;
    if (solving) {
        int row = int(UV2.x+0.5);
        int col = int(UV.x*15.0+0.5);
        vec3 a = edge(col,row,0), b = edge(col,row,1);
        vec3 along = normalize(center(col+1,row)-center(col-1,row));
        vec3 across = normalize(b-a);
        vec3 normal = normalize(cross(along,across));
        across = normalize(cross(normal,along));
        if (kind < 1.5) {
            float angle = UV.y * TAU;
            NORMAL = across*cos(angle)+normal*sin(angle);
            VERTEX = 0.5*(a+b+NORMAL*length(b-a));
        } else {
            VERTEX = mix(a,b,UV.y);
            NORMAL = normal;
        }
    }
}
void fragment() {
    vec3 hemp = mix(vec3(0.18,0.145,0.10),vec3(0.27,0.24,0.16), 0.5+0.5*sin(UV.y*30.0+section*110.0));
    vec3 cloth = kind < 1.5 ? mix(vec3(0.59,0.24,0.10),vec3(0.61,0.55,0.45),step(0.48,fract(section*4.0))) : vec3(0.28,0.24,0.16);
    ALBEDO = kind < 0.5 ? hemp : cloth;
    ROUGHNESS = kind < 0.5 ? 0.67 : 0.90;
    BACKLIGHT = kind < 0.5 ? vec3(0) : 0.24 * cloth;
}
