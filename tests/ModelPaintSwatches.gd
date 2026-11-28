extends RefCounted

const SEGMENTS := 64
# Radius and height of a two-material bottle. Every ring has the same tangent spacing.
const PROFILE := [Vector2(0.37, 0.02), Vector2(0.54, 0.09), Vector2(0.62, 0.28),
	Vector2(0.69, 0.78), Vector2(0.62, 1.25), Vector2(0.48, 1.49),
	Vector2(0.26, 1.66), Vector2(0.23, 1.75), Vector2(0.25, 1.83),
	Vector2(0.24, 1.92), Vector2(0.21, 1.94), Vector2(0.20, 1.83)]

static func standard(tint: Color, roughness: float, metalness := 0.0) -> StandardMaterial3D:
	var finish := StandardMaterial3D.new()
	finish.albedo_color = tint
	finish.roughness = roughness
	finish.metallic = metalness
	return finish

static func standing_mesh(owner: Node3D, mesh: Mesh, position: Vector3) -> MeshInstance3D:
	var model := MeshInstance3D.new()
	model.mesh = mesh
	model.position = position
	owner.add_child(model)
	return model

static func unglazed(owner: Node3D) -> MeshInstance3D:
	var clay := SphereMesh.new()
	clay.radius = 0.65
	clay.height = 1.3
	clay.radial_segments = 64
	clay.rings = 32
	return standing_mesh(owner, clay, Vector3(-1.68, 0.65, 0.03))

static func painted_glaze() -> StandardMaterial3D:
	var base := Image.create_empty(4, 64, false, Image.FORMAT_RGB8)
	base.fill(Color("#367b77"))
	base.fill_rect(Rect2i(0, 46, 4, 3), Color("#9a9d75"))
	base.fill_rect(Rect2i(0, 51, 4, 1), Color("#b9a377"))
	base.generate_mipmaps()
	var glaze := standard(Color.WHITE, 0.34, 0.06)
	glaze.albedo_texture = ImageTexture.create_from_image(base)
	return glaze

static func vertex_at(builder: SurfaceTool, row: int, column: int) -> void:
	var profile: Vector2 = PROFILE[row]
	var tangent: Vector2 = PROFILE[mini(row + 1, PROFILE.size() - 1)] - PROFILE[maxi(row - 1, 0)]
	var angle := TAU * float(column) / SEGMENTS
	var radial := Vector3(cos(angle), 0, sin(angle))
	builder.set_normal((radial * tangent.y - Vector3.UP * tangent.x).normalized())
	builder.set_uv(Vector2(float(column) / SEGMENTS, profile.y / 1.94))
	builder.add_vertex(radial * profile.x + Vector3.UP * profile.y)

static func lathe_surface(mesh: ArrayMesh, first: int, last: int, finish: Material) -> void:
	var builder := SurfaceTool.new()
	builder.begin(Mesh.PRIMITIVE_TRIANGLES)
	builder.set_material(finish)
	for row in range(first, last):
		for col in SEGMENTS:
			for corner: Vector2i in [Vector2i(0,0), Vector2i(0,1), Vector2i(1,1),
					Vector2i(0,0), Vector2i(1,1), Vector2i(1,0)]:
				vertex_at(builder, row + corner.x, col + corner.y)
	builder.index()
	builder.commit(mesh)

static func gltf_bottle() -> Node3D:
	var vessel := MeshInstance3D.new()
	vessel.name = "GlazedVessel"
	var mesh := ArrayMesh.new()
	lathe_surface(mesh, 0, 7, painted_glaze())
	lathe_surface(mesh, 7, PROFILE.size() - 1, standard(Color("#bc985a"), 0.29, 0.82))
	vessel.mesh = mesh
	var document := GLTFDocument.new()
	var packed := GLTFState.new()
	var error := document.append_from_scene(vessel, packed)
	vessel.free()
	assert(error == OK, "Failed to encode the two-surface glTF.")
	var bytes := document.generate_buffer(packed)
	var opened := GLTFState.new()
	error = document.append_from_buffer(bytes, "", opened)
	assert(error == OK, "Failed to decode the glTF.")
	return document.generate_scene(opened)

static func terracotta_jar(owner: Node3D) -> MeshInstance3D:
	var clay := ShaderMaterial.new()
	clay.shader = Shader.new()
	clay.shader.code = """shader_type spatial;
uniform vec4 fired_clay : source_color = vec4(0.69, 0.33, 0.19, 1.0);
void fragment() { ALBEDO = fired_clay.rgb; ROUGHNESS = 0.83; }
void light() { DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * max(dot(NORMAL, LIGHT), 0.0) / PI; }
"""
	var profile := ArrayMesh.new()
	lathe_surface(profile, 0, PROFILE.size() - 1, clay)
	var model := standing_mesh(owner, profile, Vector3(1.70, 0, -0.24))
	model.scale = Vector3(0.88, 0.64, 0.88)
	return model

static func samples(owner: Node3D) -> void:
	var pebble := SphereMesh.new()
	pebble.radial_segments = 16
	pebble.rings = 8
	pebble.material = standard(Color("#57758c"), 0.85)
	var instanced := MultiMesh.new()
	instanced.transform_format = MultiMesh.TRANSFORM_3D
	instanced.mesh = pebble
	instanced.instance_count = 3
	for i in 3:
		var shape := Basis(Vector3.UP, 0.6 * i).scaled(Vector3(0.60, 0.27, 0.42))
		instanced.set_instance_transform(i, Transform3D(shape, Vector3(0.94 + i * 0.46, 0.14, 0.88 + sin(i) * 0.28)))
	var pebbles := MultiMeshInstance3D.new()
	pebbles.multimesh = instanced
	owner.add_child(pebbles)

static func floor_mesh(owner: Node3D) -> void:
	var slab := BoxMesh.new()
	slab.size = Vector3(6.15, 0.14, 3.05)
	var model := standing_mesh(owner, slab, Vector3(0, -0.085, 0.05))
	model.material_override = standard(Color("#44515b"), 0.95)
