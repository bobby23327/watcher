extends RefCounted

class Interval extends RefCounted:
	var begin_us := 0
	var end_us := 0

class Edge extends Node:
	var interval: Interval
	var opening: bool

	func _process(_delta: float) -> void:
		var now := Time.get_ticks_usec()
		if opening: interval.begin_us = now
		else: interval.end_us = now

var fields := PackedStringArray()
var intervals: Array[Interval] = []
var skipped_subthread := 0

func install(nodes: Array[Node]) -> void:
	for node in nodes:
		if not runs_on_main(node):
			skipped_subthread += 1
			continue
		var interval := Interval.new()
		var before := create_edge(interval, node.process_priority, true)
		var after := create_edge(interval, node.process_priority, false)
		var parent := node.get_parent()
		parent.add_child(before)
		parent.move_child(before, node.get_index())
		node.add_child(after)
		node.move_child(after, 0)
		var path := str(node.get_path())
		fields.append_array(PackedStringArray([path + ".offset_us", path + ".duration_us"]))
		intervals.append(interval)
	if not intervals.is_empty(): fields.append("process_callbacks_total_us")

func collect(scene_begin_us: int) -> PackedFloat64Array:
	var row := PackedFloat64Array()
	if intervals.is_empty(): return row
	var total := 0
	for interval in intervals:
		if interval.begin_us < scene_begin_us or interval.end_us < interval.begin_us:
			row.append(0)
			row.append(0)
			continue
		var duration := interval.end_us - interval.begin_us
		row.append(interval.begin_us - scene_begin_us)
		row.append(duration)
		total += duration
	row.append(total)
	return row

func runs_on_main(node: Node) -> bool:
	while node != null:
		match node.process_thread_group:
			Node.PROCESS_THREAD_GROUP_MAIN_THREAD: return true
			Node.PROCESS_THREAD_GROUP_SUB_THREAD: return false
		node = node.get_parent()
	return true

func create_edge(interval: Interval, priority: int, opening: bool) -> Edge:
	var edge := Edge.new()
	edge.process_priority = priority
	edge.interval = interval
	edge.opening = opening
	return edge
