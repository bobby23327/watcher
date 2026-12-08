extends SceneTree

const ROCKS := preload("res://world/island/window_station/window.glb")
const OUTPUT := "res://world/island/window_station/rock_collision.scn"


func _initialize() -> void:
	var source := ROCKS.instantiate()
	var baked := Node3D.new()
	baked.name = "WatchRockCollision"
	var vertices := 0
	for rock: MeshInstance3D in source.find_children("*", "MeshInstance3D"):
		var count := add_collision(baked, rock)
		if count == 0:
			push_error("Invalid WATCH collision source: " + str(rock.name))
			vertices = 0
			break
		vertices += count
	source.free()
	var status := save_bake(baked) if vertices > 0 else ERR_INVALID_DATA
	if status == OK:
		print("WATCH collision bake: %d rocks, %d triangles." % [baked.get_child_count(), vertices / 3.0])
	else:
		push_error("Cannot bake WATCH rock collision: " + error_string(status))
	baked.free()
	quit(status)


func add_collision(baked: Node3D, rock: MeshInstance3D) -> int:
	if rock.mesh == null or baked.has_node(NodePath(rock.name)):
		return 0
	var shape := rock.mesh.create_trimesh_shape()
	if shape == null:
		return 0
	var vertices := shape.get_faces().size()
	if vertices == 0:
		return 0
	shape.backface_collision = true
	var body := StaticBody3D.new()
	body.name = rock.name
	body.transform = rock.transform
	baked.add_child(body)
	body.owner = baked
	var collider := CollisionShape3D.new()
	collider.name = "CollisionShape3D"
	collider.shape = shape
	body.add_child(collider)
	collider.owner = baked
	return vertices


func save_bake(baked: Node3D) -> Error:
	var packed := PackedScene.new()
	var status := packed.pack(baked)
	if status != OK:
		return status
	return ResourceSaver.save(packed, OUTPUT, ResourceSaver.FLAG_COMPRESS)
