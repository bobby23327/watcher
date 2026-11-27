extends "res://tests/ShoreVolumeRender.gd"

const ORBIT_FOCUS := Vector3(0.0, 5.0, 1.5)
const ORBIT_RADIUS_M := 26.0
const ORBIT_STEP_DEG := 5
const SIDE_VISIBLE_FRACTION := 0.45
const MIN_NEXT_MASK_IOU := 0.45
const VISIBLE_CONTRAST := 0.035

class Silhouette:
	var mask := PackedByteArray()
	var area := 0


func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Spray orbit regression requires Forward+.")
		quit(1)
		return
	set_up_field()
	set_up_spray()
	plate.hide()
	field.size = Vector2i(256, 192)
	eye.set_perspective(48.0, 0.05, 90.0)
	var material := spray.material_override as ShaderMaterial
	set_surge_environment(material)
	material.set_shader_parameter("impact_clock", SURGE_FORM_AGE_S)
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	spray.hide()
	var background := (await capture()).get_pixel(0, 0).get_luminance()
	spray.show()
	var passed := true
	for pass_material: ShaderMaterial in [material, half_spray_material(material)]:
		spray.material_override = pass_material
		var horizon_ok := await sweep(false, background)
		var overhead_ok := await sweep(true, background)
		passed = passed and horizon_ok and overhead_ok
	if not passed: push_error("The airborne curtain disappeared or its silhouette jumped on the camera orbit.")
	quit(0 if passed else 1)


func sweep(overhead: bool, background: float) -> bool:
	var areas := PackedInt32Array()
	var previous: Silhouette
	var minimum_iou := 1.0
	var worst_angle := 0
	var last_angle := 180 if overhead else 360
	for angle in range(0, last_angle + 1, ORBIT_STEP_DEG):
		point_camera(angle, overhead)
		var now := silhouette(await capture(), background)
		areas.append(now.area)
		if previous != null:
			var iou := overlap(previous, now)
			if iou < minimum_iou:
				minimum_iou = iou
				worst_angle = angle
		previous = now
	var side := areas[90 / ORBIT_STEP_DEG] / maxf(1.0, areas[0])
	var mode := (spray.material_override as ShaderMaterial).shader.resource_path.get_file()
	print("%s %s: front/90deg/180deg %d/%d/%d pixels, 90deg/front %.3f, min consecutive IoU %.3f at %d deg."
			% [mode, "vertical" if overhead else "horizontal", areas[0], areas[90 / ORBIT_STEP_DEG],
				areas[180 / ORBIT_STEP_DEG], side, minimum_iou, worst_angle])
	var visible := not areas.has(0) and (overhead or side >= SIDE_VISIBLE_FRACTION)
	return visible and minimum_iou >= MIN_NEXT_MASK_IOU


func point_camera(angle: float, overhead: bool) -> void:
	var radians := deg_to_rad(angle)
	var facing := Vector3(0.0, sin(radians), cos(radians)) if overhead else Vector3(sin(radians), 0.12, cos(radians)).normalized()
	var up := Vector3(0.0, cos(radians), -sin(radians)) if overhead else Vector3.UP
	eye.look_at_from_position(ORBIT_FOCUS + ORBIT_RADIUS_M * facing, ORBIT_FOCUS, up)


func silhouette(frame: Image, background: float) -> Silhouette:
	var result := Silhouette.new()
	result.mask.resize(frame.get_width() * frame.get_height())
	for y in frame.get_height():
		for x in frame.get_width():
			if absf(frame.get_pixel(x, y).get_luminance() - background) > VISIBLE_CONTRAST:
				result.mask[y * frame.get_width() + x] = 1
				result.area += 1
	return result


func overlap(before: Silhouette, after: Silhouette) -> float:
	var common := 0
	for index in before.mask.size(): common += before.mask[index] & after.mask[index]
	return common / maxf(1.0, before.area + after.area - common)
