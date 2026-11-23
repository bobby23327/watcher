@tool
extends EditorScenePostImport

const HARDWARE_SHADER := preload("res://world/lighthouse/patina.gdshader")
const FERROUS_OXIDE := Color("#885332")
const COPPER_OXIDE := Color("#629187")
const LICHEN := Color("#50574b")
const WOOD_GRAIN := Color("#514638")
const FINISHES := {
    "Dressed granite": [LICHEN, 0.94],
    "Salted sandstone": [LICHEN, 0.72],
    "Weathered copper": [COPPER_OXIDE, 0.92],
    "Folded copper seams": [COPPER_OXIDE, 0.78],
    "Tarred cast iron": [FERROUS_OXIDE, 0.74],
    "Verdigris enamel": [FERROUS_OXIDE, 0.54],
    "Oxidised fasteners": [FERROUS_OXIDE, 0.86],
    "Salt bleached oak": [WOOD_GRAIN, 0.93],
    "Worn brass": [COPPER_OXIDE, 0.50]
}


func _post_import(scene: Node) -> Object:
    for node: Node in scene.find_children("*", "MeshInstance3D", true, false):
        var geometry := (node as MeshInstance3D).mesh
        for index in geometry.get_surface_count():
            var finish := geometry.surface_get_material(index) as StandardMaterial3D
            if finish and FINISHES.has(finish.resource_name):
                geometry.surface_set_material(index, _weathered_finish(finish))
    return scene


func _weathered_finish(source: StandardMaterial3D) -> ShaderMaterial:
    var patina := ShaderMaterial.new()
    var finish: Array = FINISHES[source.resource_name]
    patina.shader = HARDWARE_SHADER
    patina.resource_name = source.resource_name
    patina.set_shader_parameter("pigment", source.albedo_color)
    patina.set_shader_parameter("metalness", source.metallic)
    patina.set_shader_parameter("deposit", finish[0])
    patina.set_shader_parameter("pitting", finish[1])
    patina.set_shader_parameter("timber_grain", 1.0 if source.resource_name == "Salt bleached oak" else 0.0)
    return patina
