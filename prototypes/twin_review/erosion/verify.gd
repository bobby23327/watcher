extends SceneTree

const Reader = preload("res://world/island/window_station/ReviewLayout.cs")
const Geology = preload("res://world/island/window_station/WindowGeology.cs")
const DEFAULT_LAYOUT := "res://prototypes/twin_review/layouts/window.json"
const FOUNDATION_RADIUS_M := 5.55
const RING_SAMPLES := 40
const CAP_TOLERANCE_M := 0.015

func _initialize() -> void:
	check.call_deferred()

func check() -> void:
	var args := OS.get_cmdline_user_args()
	var path := DEFAULT_LAYOUT if args.is_empty() else args[0]
	var layout: Dictionary = Reader.new().Read(path)
	var coast := Node3D.new()
	root.add_child(coast)
	Geology.new().Build(coast, layout.rocks, StandardMaterial3D.new())
	await physics_frame
	await physics_frame
	var triangles := verify_shells(layout.rocks, coast)
	if triangles < 1 or not check_foundation(coast, layout.tower):
		quit(1)
		return
	print("EROSION_RUNTIME PASS shells=%d triangles=%d summit=%.2f" % [coast.get_child_count(), triangles, layout.tower.y])
	coast.queue_free()
	await process_frame
	quit()

func verify_shells(rocks: Array, coast: Node3D) -> int:
	var total := 0
	for rock: Dictionary in rocks:
		if not rock.has("baked_rock_mesh"):
			push_error("Missing the imported erosion mesh on " + rock.name)
			return -1
		var instance := coast.get_node(rock.name) as MeshInstance3D
		var body := instance.get_child(0) as StaticBody3D
		var hull := (body.get_child(0) as CollisionShape3D).shape as ConcavePolygonShape3D
		if instance.mesh != rock.baked_rock_mesh or hull.get_faces() != instance.mesh.get_faces():
			push_error("Imported display and collision triangles disagree on " + rock.name)
			return -1
		total += instance.mesh.get_faces().size() / 3
	return total

func check_foundation(coast: Node3D, tower: Vector3) -> bool:
	var space := coast.get_world_3d().direct_space_state
	for i in RING_SAMPLES + 1:
		var angle := TAU * i / RING_SAMPLES
		var p := tower if i == RING_SAMPLES else tower + Vector3(cos(angle), 0, sin(angle)) * FOUNDATION_RADIUS_M
		var query := PhysicsRayQueryParameters3D.create(p + Vector3.UP, p + Vector3.DOWN)
		var hit := space.intersect_ray(query)
		if hit.is_empty() or absf(hit.position.y - tower.y) > CAP_TOLERANCE_M:
			push_error("Lost the eroded summit foundation at " + str(p))
			return false
	return true
