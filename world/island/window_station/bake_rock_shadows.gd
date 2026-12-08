extends SceneTree

const ROCKS := preload("res://world/island/window_station/window.glb")
const OUTPUT := "res://world/island/window_station/rock_shadows.scn"
const CELL_METERS := Vector3(40.0, 24.0, 40.0)
const SHADOW_LOD_BIAS := 0.26
# Keep these volumes inside solid rock across the visible sections' baked LODs.
const CLIFF_OCCLUDER_BOUNDS := {
	"SummitBaseCore": AABB(Vector3(-20, 4, -10), Vector3(16, 48, 16)),
	"SummitUpperCore": AABB(Vector3(-17, 52, -7), Vector3(10, 20, 10)),
	"ObservatoryHeadCore": AABB(Vector3(25, 3, -85), Vector3(26, 6, 14)),
	"HeadlandBeachCore": AABB(Vector3(-67, 2, -3), Vector3(12, 4, 8)),
}

func _initialize() -> void:
	var source := ROCKS.instantiate()
	var cells := partition_rocks(source)
	source.free()
	var shadows := build_scene(cells)
	add_cliff_occluders(shadows)
	var packed := PackedScene.new()
	var status := packed.pack(shadows)
	if status == OK: status = ResourceSaver.save(packed, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	shadows.free()
	if status != OK: push_error("Could not bake WATCH rock shadows: " + error_string(status))
	quit(status)

func build_scene(cells: Dictionary[Vector3i, Array]) -> Node3D:
	var shadows := Node3D.new()
	shadows.name = "RockShadows"
	var keys := cells.keys()
	keys.sort()
	var faces := 0
	for cell: Vector3i in keys:
		var vertices := PackedVector3Array(cells[cell])
		var caster := MeshInstance3D.new()
		caster.name = "RockShadow_%d_%d_%d" % [cell.x, cell.y, cell.z]
		caster.mesh = build_caster(vertices)
		caster.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
		caster.gi_mode = GeometryInstance3D.GI_MODE_DISABLED
		caster.lod_bias = SHADOW_LOD_BIAS
		shadows.add_child(caster)
		caster.owner = shadows
		faces += vertices.size() / 3
	print("WATCH rock shadows: %d cells with %d full-detail triangles." % [keys.size(), faces])
	return shadows

func add_cliff_occluders(shadows: Node3D) -> void:
	for label: String in CLIFF_OCCLUDER_BOUNDS:
		var bounds: AABB = CLIFF_OCCLUDER_BOUNDS[label]
		var box := BoxOccluder3D.new()
		box.size = bounds.size
		var occluder := OccluderInstance3D.new()
		occluder.name = label
		occluder.position = bounds.get_center()
		occluder.occluder = box
		shadows.add_child(occluder)
		occluder.owner = shadows

func partition_rocks(source: Node3D) -> Dictionary[Vector3i, Array]:
	var cells: Dictionary[Vector3i, Array] = {}
	for rock: MeshInstance3D in source.find_children("*", "MeshInstance3D"):
		assert(rock.transform.is_equal_approx(Transform3D.IDENTITY), "Unexpected eroded rock transform on " + str(rock.name))
		var triangles := rock.mesh.get_faces()
		for i in range(0, triangles.size(), 3):
			var center := (triangles[i] + triangles[i + 1] + triangles[i + 2]) / 3.0
			var cell := Vector3i((center / CELL_METERS).floor())
			if not cells.has(cell): cells[cell] = []
			for j in 3: cells[cell].append(triangles[i + j])
	assert(not cells.is_empty(), "The WATCH erosion bake contains no triangles for shadows.")
	return cells

func build_caster(triangles: PackedVector3Array) -> ArrayMesh:
	var builder := SurfaceTool.new()
	builder.begin(Mesh.PRIMITIVE_TRIANGLES)
	# The shadow simplifier uses positions alone and preserves the cell borders across LODs.
	builder.set_normal(Vector3.UP)
	for vertex in triangles: builder.add_vertex(vertex)
	builder.index()
	var arrays := builder.commit_to_arrays()
	var importer := ImporterMesh.new()
	importer.add_surface(Mesh.PRIMITIVE_TRIANGLES, arrays)
	importer.generate_lods(60.0, 0.0, [])
	var lods := {}
	for i in importer.get_surface_lod_count(0):
		lods[importer.get_surface_lod_size(0, i)] = importer.get_surface_lod_indices(0, i)
	var mesh := ArrayMesh.new()
	arrays[Mesh.ARRAY_NORMAL] = null
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], lods)
	return mesh
