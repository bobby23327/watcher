#[compute]
#version 450
// Each workgroup owns both selvages of one strip or cable. All constraints stay in shared memory.
layout(local_size_x=32) in;
struct Span { vec4 start; vec4 end; vec4 profile; vec4 across; };
layout(set=0,binding=0,std430) readonly buffer Survey { Span spans[]; };
layout(rgba32f,set=0,binding=1) uniform image2D history;
layout(push_constant,std430) uniform Step { vec4 wind[4]; vec4 eye_clock; vec4 timing; } p;
shared vec3 nodes[32];
shared vec3 rest[32];

void pull(inout vec3 sum, int i, int j) {
    vec3 d = nodes[j] - nodes[i];
    sum += d * (1.0 - length(rest[j]-rest[i])/max(length(d), 0.00001));
}

void main() {
    int i = int(gl_LocalInvocationID.x), id = int(gl_WorkGroupID.x);
    int section = i % 16, side = i / 16;
    float t = float(section)/15.0;
    Span span = spans[id];
    vec3 axis = span.across.xyz;
    vec3 line = mix(span.start.xyz, span.end.xyz, t);
    line.y -= span.profile.z * 4.0*t*(1.0-t);
    vec3 rest_position = line + (float(side)-0.5) * axis * mix(span.profile.x,span.profile.y,t);
    ivec2 xy = ivec2(i,id*2);
    bool active_span = distance(p.eye_clock.xyz, mix(span.start.xyz,span.end.xyz,0.5)) < 60.0;
    // The entire span agrees on activity and leaves both history rows at rest.
    if (!active_span) {
        imageStore(history,xy,vec4(rest_position,1.0));
        imageStore(history,xy+ivec2(0,1),vec4(rest_position,1.0));
        return;
    }
    rest[i] = rest_position;
    vec3 flow = p.wind[int(span.across.w)].xyz;
    bool reset = p.timing.z > 0.5;
    vec3 previous = reset ? rest[i] : imageLoad(history,xy+ivec2(0,1)).xyz;
    nodes[i] = reset ? rest[i] : imageLoad(history,xy).xyz;
    barrier();
    bool pinned = section==0 || (section==15 && span.start.w>0.5);
    float dt = p.timing.x;
    float speed = length(flow);
    vec3 transverse = cross(vec3(0,1,0), flow) / max(speed,0.01);
    for (int n=0; n<int(p.timing.w); ++n) {
        vec3 here = nodes[i];
        float clock = mod(p.eye_clock.w + float(n+1)*dt, 4096.0);
        float gust = sin(clock * min(65.0, 7.0+speed*1.8) + float(id)*1.37 - 4.5*t + float(side)*0.22);
        float drag = span.start.w>0.5 ? 0.014 : 0.18;
        vec3 force = vec3(0,-9.81,0) + speed*drag*(flow+0.55*transverse*speed*gust);
        if (span.start.w < 0.5 && span.profile.w < 0.5) force += 160.0 * (rest[i]-here);
        vec3 impulse = (transverse+vec3(0,0.65,0))*p.timing.y*sin(t*3.14159)*(n==0 ? 0.07 : 0.0);
        vec3 next = pinned ? rest[i] : here + 0.94*(here-previous) + force*dt*dt + impulse;
        previous = here;
        barrier(); nodes[i] = next; barrier();
        for (int k=0;k<12;++k) {
            vec3 sum = vec3(0.0);
            float count = 1.0;
            pull(sum,i,i^16);
            if (section>0) { pull(sum,i,i-1); count+=1.0; }
            if (section<15) { pull(sum,i,i+1); count+=1.0; }
            // The diagonals resist in-plane shear, especially in a broad tarpaulin.
            if (section>0) { pull(sum,i,(i-1)^16); count+=1.0; }
            if (section<15) { pull(sum,i,(i+1)^16); count+=1.0; }
            vec3 corrected = pinned ? rest[i] : nodes[i] + sum/count * 0.92;
            barrier(); nodes[i] = corrected; barrier();
        }
    }
    imageStore(history,xy,vec4(nodes[i],1.0));
    imageStore(history,xy+ivec2(0,1),vec4(previous,1.0));
}
