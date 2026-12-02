extends SceneTree

const HERE := "res://world/island/window_habitat/"
const WOOD := "res://world/island/woodland/"
const SURVEY := "res://.godot/window-habitat/survey.json"
const OUTPUT := HERE + "growth.scn"
const WIND_PATCH := preload("res://world/island/window_habitat/WindowGrowthPatch.cs")
const GULL_SITE := preload("res://world/weather/gulls/GullPerchSource.cs")
const TURF_PRINT := preload("res://world/island/tracks/TurfFootprints.cs")
const PINE_RAIN := preload("res://world/soundscape/rain/pine_rain.tscn")
const PATCH_WIDTH := 20.0
const PLANT_DISTANCE := 82.0
const PINE_SCALE := [0.65, 0.88, 0.56]
const PINE_CARD_DISTANCE := 26.0
const PINE_CARD_MARGIN := 3.0

var habitat := Node3D.new()
var models := {}
var patches := {}
var foliage: ShaderMaterial
var pine: ShaderMaterial

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	# The dummy renderer drops MultiMesh transform buffers when ResourceSaver serializes them.
	if DisplayServer.get_name() == "headless":
		push_error("Pack this scene with a graphical Godot renderer to preserve the planted transforms.")
		quit(1)
		return
	var file := FileAccess.open(SURVEY, FileAccess.READ)
	if not file:
		push_error("Missing window rock survey: " + SURVEY)
		quit(1)
		return
	var survey: Dictionary = JSON.parse_string(file.get_as_text())
	habitat.name = "CoastalHabitat"
	prepare_models()
	for stand: Dictionary in survey.stands:
		plant(stand)
	build_turf(survey.turf)
	build_pines(survey.trees)
	build_ledges(survey.perches)
	var scene := PackedScene.new()
	var err := scene.pack(habitat)
	if err == OK: err = ResourceSaver.save(scene, OUTPUT, ResourceSaver.FLAG_COMPRESS)
	if err != OK: push_error("Could not save selected island habitat: " + error_string(err))
	habitat.free()
	quit(0 if err == OK else 1)

func paint(path: String) -> ShaderMaterial:
	var material := ShaderMaterial.new()
	material.shader = load(path)
	return material

func prepare_models() -> void:
	foliage = paint(WOOD + "foliage.gdshader")
	foliage.set_shader_parameter("blade_detail", load(WOOD + "species/blade_detail.png"))
	pine = paint(WOOD + "pine.gdshader")
	var archive := load("res://world/ecology/station/dressing.scn") as PackedScene
	var specimens := archive.instantiate()
	for kind in ["heather", "scrub"]:
		var pattern := "Heather_*" if kind == "heather" else "Shrub_*"
		var exemplar := specimens.find_child(pattern, true, false) as MultiMeshInstance3D
		assert(exemplar != null, "The existing coastal flora is missing " + kind)
		models[kind] = adapt_scrub(exemplar.multimesh.mesh)
	specimens.free()

func adapt_scrub(source: Mesh) -> ArrayMesh:
	# Old heather stores stem flex in alpha. The station foliage shader expects blade flex in UV2.
	var result := ArrayMesh.new()
	for i in source.get_surface_count():
		var arrays := source.surface_get_arrays(i)
		var colors: PackedColorArray = arrays[Mesh.ARRAY_COLOR]
		var uv := PackedVector2Array()
		var uv2 := PackedVector2Array()
		for k in colors.size():
			var leaf := colors[k]
			uv.append(Vector2(-1,0))
			uv2.append(Vector2(leaf.a*0.72,0))
			colors[k] = Color(leaf.r*leaf.r,leaf.g*leaf.g,leaf.b*leaf.b)
		arrays[Mesh.ARRAY_COLOR] = colors
		arrays[Mesh.ARRAY_TEX_UV] = uv
		arrays[Mesh.ARRAY_TEX_UV2] = uv2
		result.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,arrays)
	return result

func child(parent: Node, value: Node, label: String) -> void:
	value.name = label
	parent.add_child(value)
	value.owner = habitat

func patch(cell: Array) -> Node3D:
	var key := Vector2i(int(cell[0]), int(cell[1]))
	if not patches.has(key):
		var node := Node3D.new()
		node.set_script(WIND_PATCH)
		node.position = Vector3(key.x + 0.5,0,key.y + 0.5)*PATCH_WIDTH
		child(habitat,node,"Growth_%d_%d" % [key.x,key.y])
		patches[key] = node
	return patches[key]

func plant(stand: Dictionary) -> void:
	var host := patch(stand.cell)
	var name: String = stand.species
	if not models.has(name): models[name] = load(WOOD+"species/"+name+".res")
	var batch := MultiMesh.new()
	batch.transform_format = MultiMesh.TRANSFORM_3D
	batch.mesh = models[name]
	batch.instance_count = stand.roots.size()
	for i in batch.instance_count:
		var seat: Array = stand.roots[i]
		var basis := Basis(Vector3.UP,float(seat[3])).scaled(Vector3.ONE*float(seat[4]))
		batch.set_instance_transform(i,Transform3D(basis,point(seat)-host.position))
	var node := MultiMeshInstance3D.new()
	node.multimesh = batch
	node.material_override = foliage
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visibility_range_end = PLANT_DISTANCE
	node.visibility_range_end_margin = 10.0
	node.extra_cull_margin = 0.35
	child(host,node,name)

func point(floats: Array, start: int = 0) -> Vector3:
	return Vector3(float(floats[start]),float(floats[start+1]),float(floats[start+2]))

func build_turf(vertices: Array) -> void:
	var soil := SurfaceTool.new()
	soil.begin(Mesh.PRIMITIVE_TRIANGLES)
	for v: Array in vertices:
		soil.set_normal(point(v,3))
		soil.set_uv(Vector2(0.22,0))
		soil.set_uv2(Vector2(0.81,0.37))
		soil.add_vertex(point(v))
	soil.index()
	var mat := paint(WOOD+"turf.gdshader")
	mat.resource_local_to_scene = true
	mat.set_shader_parameter("turf_detail",load(WOOD+"species/turf_detail.png"))
	mat.set_shader_parameter("turf_slope",load(WOOD+"species/turf_slope.png"))
	var node := MeshInstance3D.new()
	node.mesh = soil.commit()
	node.material_override = mat
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	child(habitat,node,"RootMats")
	var peat := StaticBody3D.new()
	child(node,peat,"Peat")
	var surface := CollisionShape3D.new()
	surface.shape = node.mesh.create_trimesh_shape()
	child(peat,surface,"GrassSurface")
	var footprints := Node.new()
	footprints.set_script(TURF_PRINT)
	child(peat,footprints,"Footprints")
	footprints.set("SurfaceMesh",node)

func build_pines(trees: Array) -> void:
	var grove := Node3D.new()
	child(habitat,grove,"PineSites")
	for i in trees.size():
		var tree: Dictionary = trees[i]
		var site := Node3D.new()
		site.set_script(WIND_PATCH)
		site.set("GaleTravel",0.087)
		site.position = point(tree.at)
		child(grove,site,tree.name)
		var kind: String = ["salt_pine","shore_pine","forked_pine"][i]
		var pose := Transform3D(Basis(Vector3.UP, float(i) * 1.9 + 0.6).scaled(Vector3.ONE * PINE_SCALE[i]), Vector3.ZERO)
		var far_crown := pine_crown(WOOD + "species/" + kind + "_lod.res", pose)
		far_crown.visibility_range_begin = PINE_CARD_DISTANCE
		far_crown.visibility_range_begin_margin = PINE_CARD_MARGIN
		child(site, far_crown, "DistantCrown")
		var crown := pine_crown(WOOD + "species/" + kind + ".res", pose)
		crown.visibility_parent = NodePath("../DistantCrown")
		child(site, crown, "Crown")
		tree_trunk(site, kind, pose)
		child(site,PINE_RAIN.instantiate(),"Rain")

func pine_crown(path: String, pose: Transform3D) -> MeshInstance3D:
	var crown := MeshInstance3D.new()
	crown.mesh = load(path) as ArrayMesh
	assert(crown.mesh != null, "Missing pine crown mesh: " + path)
	crown.material_override = pine
	crown.transform = pose
	crown.extra_cull_margin = 0.2
	return crown

func tree_trunk(site: Node3D, kind: String, transform: Transform3D) -> void:
	var trunk := StaticBody3D.new()
	trunk.transform = transform
	child(site,trunk,"Trunk")
	var shape := CollisionShape3D.new()
	shape.shape = load(WOOD+"species/"+kind+"_trunk.res")
	child(trunk,shape,"Collision")

func build_ledges(perches: Dictionary) -> void:
	for label in ["Mainland","Observation"]:
		var support := StaticBody3D.new()
		support.collision_layer = 0
		support.collision_mask = 0
		child(habitat,support,label+"Ledges")
		var data := PackedVector3Array()
		for vertex: Array in perches[label]: data.append(point(vertex))
		var surface := ConcavePolygonShape3D.new()
		surface.set_faces(data)
		var shape := CollisionShape3D.new()
		shape.shape = surface
		child(support,shape,"SampledRock")
		var source := Node.new()
		source.set_script(GULL_SITE)
		child(support,source,"Perches")
		source.set("Surface",shape)
