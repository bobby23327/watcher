shader_type spatial;

// Match Godot Forward+'s unassigned surface, including roughness in the vertex pass.
void vertex() {
    ROUGHNESS = 0.8;
}

void fragment() {
    ALBEDO = vec3(0.6);
    ROUGHNESS = 0.8;
    METALLIC = 0.2;
}
