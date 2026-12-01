extends SceneTree

const OUTPUT := "res://game/voyage/boat/equipment/bilge_hardware.res"
const RIM_HEIGHT := 0.454
const GRATE_PITCH := 0.17

func _initialize() -> void:
	var hardware := ArrayMesh.new()
	_commit_well(hardware)
	_commit_steel(hardware)
	_commit_pump(hardware)
	_commit_outlet_bore(hardware)
	var error := ResourceSaver.save(hardware, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	if error != OK:
		push_error("Could not save bilge hardware (error %s)." % error)
	quit(error)

func _commit_well(hardware: ArrayMesh) -> void:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	_box(surface, Vector3(1.36, 0.012, 0.51), Vector3(0, 0.006, 0))
	for side: float in [-1.0, 1.0]:
		_box(surface, Vector3(1.40, 0.452, 0.020), Vector3(0, 0.226, side * 0.265))
		_box(surface, Vector3(0.020, 0.452, 0.51), Vector3(side * 0.69, 0.226, 0))
	_commit(hardware, surface, "WellCoating")

func _commit_steel(hardware: ArrayMesh) -> void:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	for side: float in [-1.0, 1.0]:
		_box(surface, Vector3(1.40, 0.012, 0.024), Vector3(0, RIM_HEIGHT, side * 0.263))
		_box(surface, Vector3(0.024, 0.012, 0.51), Vector3(side * 0.688, RIM_HEIGHT, 0))
	for bar in range(-3, 4):
		_box(surface, Vector3(0.014, 0.012, 0.51), Vector3(bar * GRATE_PITCH, RIM_HEIGHT, 0))
	_cylinder(surface, Vector3(0.028, 0.035, 0.055), Vector3(1.252, 0.312, 0.025), -PI / 2.0)
	_commit(hardware, surface, "GratedSteel")

func _commit_pump(hardware: ArrayMesh) -> void:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	_cylinder(surface, Vector3(0.071, 0.088, 0.060), Vector3(0.48, 0.042, 0.10), 0)
	_commit(hardware, surface, "PumpHousing")

func _commit_outlet_bore(hardware: ArrayMesh) -> void:
	var surface := SurfaceTool.new()
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	_cylinder(surface, Vector3(0.017, 0.017, 0.008), Vector3(1.279, 0.312, 0.025), -PI / 2.0)
	_commit(hardware, surface, "OutletInterior")

func _box(surface: SurfaceTool, size: Vector3, center: Vector3) -> void:
	var box := BoxMesh.new()
	box.size = size
	surface.append_from(box, 0, Transform3D(Basis.IDENTITY, center))

func _cylinder(surface: SurfaceTool, size: Vector3, center: Vector3, roll: float) -> void:
	var cylinder := CylinderMesh.new()
	cylinder.top_radius = size.x
	cylinder.bottom_radius = size.y
	cylinder.height = size.z
	cylinder.radial_segments = 16
	cylinder.rings = 0
	surface.append_from(cylinder, 0, Transform3D(Basis(Vector3.BACK, roll), center))

func _commit(hardware: ArrayMesh, surface: SurfaceTool, name: String) -> void:
	surface.commit(hardware)
	hardware.surface_set_name(hardware.get_surface_count() - 1, name)
