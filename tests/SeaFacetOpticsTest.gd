extends SceneTree

const PROBE_SHADER := """
shader_type canvas_item;
render_mode unshaded, blend_disabled;
#include "res://world/weather/solar_surface_brdf.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#include "res://world/weather/sea_facet_optics.gdshaderinc"

vec4 facet_cosines(float tilt) {
	vec2 normal = vec2(sin(tilt), cos(tilt));
	vec2 to_light = vec2(0.8, 0.6), to_eye = vec2(-0.8, 0.6);
	return vec4(dot(normal, to_light), dot(normal, to_eye), normal.y, 0.6);
}

void fragment() {
	int cell = int(FRAGCOORD.x);
	vec4 cosines = facet_cosines(cell == 0 ? 0.063 : 0.180);
	vec3 f0 = vec3(SEA_NORMAL_INCIDENCE_REFLECTANCE);
	const float roughness = 0.26;
	const float full_variance = roughness * roughness * roughness * roughness;
	float old_lobe = ggx_reflection(cosines, roughness, f0, 0.0).r;
	float lobe = sea_facet_reflection(cosines, roughness, full_variance, f0, 0.0, 1.0).r;
	COLOR = vec4(old_lobe, lobe, sea_facet_reflection(cosines, roughness, full_variance, f0, 0.0, 0.0).r, 1.0);
	if (cell == 2) {
		COLOR.rgb = vec3(lobe / cosines.x, sea_facet_reflection(cosines.yxzw, roughness, full_variance, f0, 0.0, 1.0).r / cosines.y,
				sea_beckmann_reflection(vec4(0.0, 1.0, 0.5, 0.5), 0.0, f0).r);
	} else if (cell == 3) {
		COLOR.rgb = vec3(sea_rough_fresnel(1.0, 0.20, sea_reference_optics), sea_rough_fresnel(0.5, 0.20, sea_reference_optics),
				sea_rough_fresnel(0.0, 0.20, sea_reference_optics));
	} else if (cell == 4) {
		COLOR.rgb = vec3(sea_facet_scatter(facet_cosines(0.0), 1.0, 0.0).g,
				sea_facet_scatter(vec4(0.6, 0.12, 0.8, 0.2), 0.0, 1.0).g,
				sea_facet_scatter(facet_cosines(0.0), 0.0, 0.0).g);
	} else if (cell == 5) {
		vec4 aligned = facet_cosines(0.0);
		float clear = sea_beckmann_reflection(aligned, full_variance * 0.42, f0).r;
		float unresolved = sea_beckmann_reflection(aligned, full_variance * 0.42 + 0.01, f0).r;
		COLOR.rgb = vec3(clear, unresolved, sea_beckmann_reflection(aligned, full_variance, f0).r);
	}
}
"""

func _initialize() -> void:
	call_deferred("_probe")

func _probe() -> void:
	var sea := load("res://world/weather/ocean.gdshader") as Shader
	if not sea or not sea.get_shader_uniform_list().any(func(p: Dictionary) -> bool: return p.name == &"sea_reference_optics"):
		_fail("The production surface did not publish the optical blend.")
		return
	var shader := Shader.new()
	shader.code = PROBE_SHADER
	if shader.get_shader_uniform_list().is_empty():
		_fail("The optical probe did not compile.")
		return
	if "--parse-only" in OS.get_cmdline_user_args():
		quit()
		return
	if not RenderingServer.get_rendering_device():
		_fail("Use Forward+ to measure the sea reflection lobes.")
		return
	var material := ShaderMaterial.new()
	material.shader = shader
	var field := _make_target(material)
	var original := await _read(field, material, 0.0)
	var optical := await _read(field, material, 1.0)
	var passed := _check_response(original, optical)
	field.queue_free()
	await field.tree_exited
	quit(0 if passed else 1)

func _make_target(material: ShaderMaterial) -> SubViewport:
	var field := SubViewport.new()
	field.size = Vector2i(8, 4)
	field.disable_3d = true
	field.use_hdr_2d = true
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var canvas := ColorRect.new()
	canvas.size = Vector2(field.size)
	canvas.material = material
	field.add_child(canvas)
	root.add_child(field)
	return field

func _read(field: SubViewport, material: ShaderMaterial, strength: float) -> Image:
	material.set_shader_parameter(&"sea_reference_optics", strength)
	for i in 3:
		await RenderingServer.frame_post_draw
	return field.get_texture().get_image()

func _check_response(old: Image, optical: Image) -> bool:
	var centre := optical.get_pixel(0, 0)
	var shoulder := optical.get_pixel(1, 0)
	var reciprocity := optical.get_pixel(2, 0)
	var fresnel := optical.get_pixel(3, 0)
	var direct := optical.get_pixel(4, 0)
	var filtered := optical.get_pixel(5, 0)
	print("Clear-water glint near its peak / on its shoulder (GGX, blended): ", centre, " / ", shoulder)
	print("Forward / reverse facet BRDF: ", reciprocity, "; legacy / smooth dielectric reflection: ",
			old.get_pixel(3, 0), " / ", fresnel, "; body / rim / closed radiance: ", direct)
	if centre.g <= centre.r * 1.1 or shoulder.g >= shoulder.r * 0.75:
		return _fail("The Gaussian slope distribution did not concentrate the glint.")
	if absf(centre.b - centre.r) > 0.0001 or absf(shoulder.b - shoulder.r) > 0.0001:
		return _fail("A closed water lobe changed the foam BRDF.")
	if absf(reciprocity.r - reciprocity.g) > 0.0002 or reciprocity.b != 0.0:
		return _fail("Facet reflection violated reciprocity or lit a back face.")
	if absf(fresnel.r - 0.0204) > 0.001 or absf(fresnel.b - 0.80) > 0.002:
		return _fail("The water interface lost its normal or rough-grazing limit.")
	if absf(fresnel.g - old.get_pixel(3, 0).g) < 0.001 or direct.r <= 0.001 or direct.g <= 0.001 or direct.b != 0.0:
		return _fail("The optical blend, admitted daylight or wet rim did not reach its intended range.")
	if not (is_finite(filtered.r) and is_finite(filtered.g) and is_finite(filtered.b)
			and filtered.r > filtered.b and filtered.b > filtered.g and filtered.g > 0.0):
		return _fail("Unresolved wave variance did not soften the narrower clear-water glint.")
	return true

func _fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
