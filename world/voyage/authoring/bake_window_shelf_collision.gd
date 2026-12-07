extends SceneTree

const SURVEY := "res://world/weather/window_coast/continental_shelf.res"
const COLLISION := "res://world/island/window_station/continental_shelf_collision.res"


func _initialize() -> void:
	var mesh := load(SURVEY) as ArrayMesh
	var shape := mesh.create_trimesh_shape()
	var error := ResourceSaver.save(shape, COLLISION, ResourceSaver.FLAG_COMPRESS)
	if error != OK:
		push_error("Cannot save " + COLLISION + ": " + error_string(error))
		quit(1)
		return
	print(COLLISION, ": ", shape.get_faces().size() / 3, " triangles")
	quit()
