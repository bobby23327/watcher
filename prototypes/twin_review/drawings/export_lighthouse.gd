extends SceneTree

const Lighthouse = preload("res://prototypes/twin_review/structure_lighthouse.gd")

func _initialize() -> void:
	export_measurements.call_deferred()

func export_measurements() -> void:
	var inputs := OS.get_cmdline_user_args()
	if inputs.size() < 2:
		fail("Expected an output directory followed by candidate layout paths.")
		return
	var directory := inputs[0]
	for source in inputs.slice(1):
		if not measure(source, directory):
			return
	quit()

func measure(source: String, directory: String) -> bool:
	var layout = JSON.parse_string(FileAccess.get_file_as_string(source))
	if not layout is Dictionary or not layout.has("tower") or not layout.has("summit_route"):
		return fail("Missing tower or summit_route in " + source)
	var tower := vector(layout.tower)
	var summit := PackedVector3Array()
	for point in layout.summit_route:
		summit.append(vector(point))
	var site := Node3D.new()
	root.add_child(site)
	Lighthouse.build(site, tower, summit)
	var prefix := directory.path_join(source.get_file().get_basename())
	var ok := write_station(site, prefix, FileAccess.get_sha256(source))
	site.free()
	return ok

func write_station(site: Node3D, prefix: String, layout_hash: String) -> bool:
	if not site.has_meta("lighthouse_route"):
		return fail("Missing lighthouse walk measurements.")
	var route: Array = []
	for point: Vector3 in site.get_meta("lighthouse_route"):
		route.append([point.x, point.y, point.z])
	var points := FileAccess.open(prefix + ".json", FileAccess.WRITE)
	if not points: return fail("Could not create " + prefix + ".json")
	points.store_string(JSON.stringify({"route": route, "layout_sha256": layout_hash}, "", true, true))
	points.close()
	var faces := FileAccess.open(prefix + ".bin", FileAccess.WRITE)
	if not faces: return fail("Could not create " + prefix + ".bin")
	for name in ["GreatStoneLighthouse", "LanternOptic", "LighthouseAscent"]:
		var part := site.get_node(name) as MeshInstance3D
		if part == null or part.mesh == null: return fail("Missing lighthouse geometry: " + str(name))
		var vertices: PackedVector3Array = part.transform * part.mesh.get_faces()
		faces.store_buffer(vertices.to_byte_array())
	faces.close()
	return true

func vector(triple: Array) -> Vector3:
	return Vector3(triple[0], triple[1], triple[2])

func fail(reason: String) -> bool:
	push_error(reason)
	quit(1)
	return false
