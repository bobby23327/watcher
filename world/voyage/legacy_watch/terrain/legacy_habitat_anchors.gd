extends RefCounted

const TERRAIN := "res://world/voyage/legacy_watch/terrain/"
const ROCK_ARCHIVES := {
	"ColumnarBasalt": "meshes/basalt_columns.res",
	"Satellite/ShatteredBasalt": "meshes/satellite_columns.res",
	"Littoral/BasaltTalus": "littoral/outcrops.res",
}
const ANCHOR_TOLERANCE_METRES := 0.002

var _hosts := TriangleMesh.new()


func _init() -> void:
	var scene := load(TERRAIN + "landform.tscn") as PackedScene
	assert(scene != null, "Missing LEGACY landform.")
	var land := scene.instantiate() as Node3D
	var faces := PackedVector3Array()
	for path: String in ROCK_ARCHIVES:
		var archive := load(TERRAIN + ROCK_ARCHIVES[path]) as ArrayMesh
		assert(archive != null, "Missing LEGACY rock archive for " + path)
		var pose := relative_pose(land.get_node(path) as Node3D, land)
		for point: Vector3 in archive.get_faces():
			faces.append(pose * point)
	land.free()
	var built := _hosts.create_from_faces(faces)
	assert(built, "Cannot index LEGACY habitat rock surfaces.")


func has_rock_contact(pose: Transform3D) -> bool:
	# Anchors were sampled on the original triangles before the render meshes were simplified.
	var offset := pose.basis.y.normalized() * ANCHOR_TOLERANCE_METRES
	return not _hosts.intersect_segment(pose.origin + offset, pose.origin - offset).is_empty()


static func relative_pose(node: Node3D, root: Node3D) -> Transform3D:
	var pose := Transform3D.IDENTITY
	while node != root:
		pose = node.transform * pose
		node = node.get_parent() as Node3D
	return pose
