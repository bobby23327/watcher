$ErrorActionPreference = 'Stop'

# Use the project engine for ConfigFile, matchn, and compressed Godot resources.
$probe = @'
extends SceneTree

const PRESET := "Windows Voyage"
const AUDIT := "tests/playthrough_audit.json"
const WATCH_LAYOUT := "world/island/window_station/window_layout.json"
const DIAGNOSTICS := {
	"voyage-replay": "tests/voyage_route_replay.tscn",
	"offshore-swell-replay": "tests/offshore_swell_replay.tscn",
	"--watch-opening-audit": "tests/StartupTimingProbe.gd",
	"startup-control-timing": "tests/ReleaseStartupControlTiming.cs",
	"shoal-islands-audit": "tests/ReleaseShoalAudit.cs",
}
const BAKE_INPUTS := [
	"world/voyage/legacy_watch/proxy.tscn",
	"world/voyage/legacy_watch/terrain/proxy_*",
	"world/voyage/island/kittiwake_proxy.tscn",
	"world/voyage/island/kittiwake_far.glb*",
]
const ROOTS := [
	"project.godot",
	"game/startup.tscn",
	"game/startup.gd",
	"game/opening_assets.tscn",
	"game/main.tscn",
	"world/watch_station.tscn",
	"world/voyage/north_reach.tres",
	"world/materials/runtime_shader_programs.scn",
	"world/voyage/pipeline_preparation/voyage_shader_programs.scn",
	"world/island/window_station/rock_collision.scn",
]
const PACKED_TYPES := ["tscn", "tres", "scn", "res"]
const TEXT_TYPES := ["tscn", "tres", "gd", "cs", "gdshader", "gdshaderinc", "glsl", "json", "godot", "import", "cfg"]
const MEASURED_TYPES := ["tscn", "scn", "tres", "res", "gdshader", "gdshaderinc", "glb"]

var files: Dictionary[String, bool] = {}
var included: Dictionary[String, String] = {}
var excluded: Dictionary[String, String] = {}
var parents: Dictionary[String, String] = {}
var required_in_pack: Dictionary[String, bool] = {}
var compiled: Dictionary[String, bool] = {}
var uid_paths: Dictionary[String, String] = {}
var type_sources: Dictionary[String, Array] = {}
var script_text: Dictionary[String, String] = {}
var resource_literal := RegEx.create_from_string(r"""["']((?:res|uid)://[^"'\r\n]+)["']""")
var relative_literal := RegEx.create_from_string(r"""(?m)^\s*(?:#include|extends)\s+["']([^"'\r\n]+)["']|\b(?:preload|load)\(\s*["']([^"'\r\n]+)["']""")
var cs_type := RegEx.create_from_string(r"(?m)^(?:(?:public|internal|sealed|abstract|static|partial|readonly|ref|file|unsafe)[ \t]+)*(?:class|struct|interface|enum|record(?:[ \t]+(?:class|struct))?)[ \t]+([A-Za-z_]\w*)")
var gd_type := RegEx.create_from_string(r"(?m)^class_name[ \t]+([A-Za-z_]\w*)")
var identifier := RegEx.create_from_string(r"\b[A-Za-z_]\w*\b")


func _initialize() -> void:
	var error := verify()
	if not error.is_empty():
		printerr(error)
		quit(1)
		return
	print_statistics()
	quit()


func verify() -> String:
	var compile_error := index_compile_items()
	if not compile_error.is_empty():
		return compile_error
	scan_tree("")
	var filter_error := index_preset()
	if not filter_error.is_empty():
		return filter_error
	index_sources()
	var roots: Array[String] = []
	roots.assign(ROOTS + DIAGNOSTICS.values())
	var audit_error := add_audit_roots(roots)
	if not audit_error.is_empty():
		return audit_error
	var closure_error := verify_closure(roots)
	return verify_exclusions() if closure_error.is_empty() else closure_error


func index_preset() -> String:
	var config := ConfigFile.new()
	var status := config.load("res://export_presets.cfg")
	if status != OK:
		return "Cannot read export_presets.cfg: %s." % error_string(status)
	var presets := Array(config.get_sections()).filter(func(section: String): return config.get_value(section, "name", "") == PRESET)
	if presets.size() != 1:
		return "Expected exactly one %s preset." % PRESET
	var section: String = presets[0]
	if config.get_value(section, "export_filter", "") != "customized":
		return "Expected a customized export filter with explicit diagnostic exceptions."
	return index_filters(config.get_value(section, "include_filter"),
		config.get_value(section, "exclude_filter"), config.get_value(section, "customized_files", {}))


func index_compile_items() -> String:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1:
		return "Expected the ExportRelease compile item list."
	for path in FileAccess.get_file_as_string(args[0]).split("\n", false):
		compiled[path] = true
	if compiled.is_empty():
		return "Cannot read ExportRelease compile items: %s." % args[0]
	return ""


func scan_tree(directory: String) -> void:
	var base := "res://" + directory
	for file in DirAccess.get_files_at(base):
		files[directory + file] = true
	for child in DirAccess.get_directories_at(base):
		# The exporter skips hidden directories, ignored trees, and nested projects.
		var prefix := base + child + "/"
		if child.begins_with(".") or FileAccess.file_exists(prefix + ".gdignore") \
				or FileAccess.file_exists(prefix + "project.godot"):
			continue
		scan_tree(directory + child + "/")


func split_filter(value: String) -> PackedStringArray:
	var patterns := PackedStringArray()
	for field in value.split(","):
		var pattern := field.strip_edges()
		if not pattern.is_empty():
			patterns.append(pattern)
	return patterns


func matching_filter(path: String, patterns: PackedStringArray) -> String:
	for pattern in patterns:
		if path.matchn(pattern) or ("res://" + path).matchn(pattern):
			return pattern
	return ""


func index_filters(include_filter: String, exclude_filter: String, modes: Dictionary) -> String:
	var includes := split_filter(include_filter)
	var excludes := split_filter(exclude_filter)
	for pattern in excludes:
		var path := pattern.trim_prefix("res://")
		if not ("*" in path or "?" in path) and not FileAccess.file_exists("res://" + path):
			return "Literal exclude_filter entry has no file: %s." % pattern
	for path in files:
		var include_match := matching_filter(path, includes)
		var exclude_match := matching_filter(path, excludes)
		if not exclude_match.is_empty():
			excluded[path] = exclude_match
		if not include_match.is_empty():
			included[path] = include_match
			if not exclude_match.is_empty():
				return "include_filter '%s' conflicts with exclude_filter '%s' on res://%s." % [include_match, exclude_match, path]
		elif export_mode(path, modes) == "remove":
			excluded[path] = "customized_files remove"
	if included.get(WATCH_LAYOUT) != WATCH_LAYOUT:
		return "Expected an exact include_filter entry for res://%s." % WATCH_LAYOUT
	return ""


func export_mode(path: String, modes: Dictionary) -> String:
	var mode: String = modes.get("res://" + path, "")
	var directory := path.get_base_dir()
	while mode.is_empty() and not directory.is_empty():
		mode = modes.get("res://" + directory + "/", "")
		directory = directory.get_base_dir()
	return mode if not mode.is_empty() else modes.get("res://", "")


func verify_exclusions() -> String:
	var required := PackedStringArray(["prototypes/*", "game/gym/*", "game/*/authoring/*", "world/authoring/*"] + BAKE_INPUTS)
	for path in files:
		var required_exclusion := not matching_filter(path, required).is_empty() \
			or ((path.begins_with("tests/") or path.matchn("world/*/authoring/*")) and not required_in_pack.has(path))
		if required_exclusion and not excluded.has(path):
			return "Expected res://%s to be excluded from %s." % [path, PRESET]
	return ""


func add_audit_roots(roots: Array[String]) -> String:
	var manifest := JSON.new()
	if manifest.parse(FileAccess.get_file_as_string("res://" + AUDIT)) != OK or not manifest.data is Array:
		return "Cannot parse %s as a case list." % AUDIT
	var release_count := 0
	for entry: Dictionary in manifest.data:
		if entry.get("phase") != "release":
			continue
		release_count += 1
		var reachable := false
		for argument: String in entry["arguments"]:
			reachable = reachable or DIAGNOSTICS.has(argument)
			var value := argument.get_slice("=", 1) if argument.begins_with("--") else argument
			if value.begins_with("res://") or value.begins_with("uid://"):
				roots.append(resource_path(value, AUDIT))
				reachable = true
		if not reachable:
			return "Release audit %s has no recognized entry point." % entry["id"]
	if release_count == 0:
		return "No Release cases found in %s." % AUDIT
	print("%s Release audit cases from %s." % [release_count, AUDIT])
	return ""


func index_sources() -> void:
	for path in files:
		var extension := path.get_extension().to_lower()
		var full_path := "res://" + path
		if (extension == "cs" and compiled.has(path)) or extension == "gd":
			var source := FileAccess.get_file_as_string(full_path)
			script_text[path] = source
			var declaration := cs_type if extension == "cs" else gd_type
			for found in declaration.search_all(source):
				var name := found.get_string(1)
				if not type_sources.has(name):
					type_sources[name] = []
				type_sources[name].append(path)
		if extension in PACKED_TYPES or files.has(path + ".import"):
			var uid := ResourceLoader.get_resource_uid(full_path)
			if uid != ResourceUID.INVALID_ID:
				uid_paths[ResourceUID.id_to_text(uid)] = path
		elif files.has(path + ".uid"):
			uid_paths[FileAccess.get_file_as_string(full_path + ".uid").strip_edges()] = path


func resource_path(reference: String, owner: String) -> String:
	if reference.begins_with("uid://"):
		var id := ResourceUID.text_to_id(reference)
		if ResourceUID.has_id(id):
			return ResourceUID.get_id_path(id).trim_prefix("res://").simplify_path()
		return uid_paths.get(reference, "")
	if reference.begins_with("res://"):
		return reference.trim_prefix("res://").simplify_path()
	return owner.get_base_dir().path_join(reference).simplify_path()


func collect_engine_links(path: String, dependencies: Dictionary) -> String:
	for entry in ResourceLoader.get_dependencies("res://" + path):
		var fields := entry.split("::", true, 2)
		var target := resource_path(fields[0], path)
		if not files.has(target) and fields.size() == 3:
			target = resource_path(fields[2], path)
		if not files.has(target):
			return "Cannot resolve %s referenced by res://%s." % [entry, path]
		dependencies[target] = true
	return ""


func collect_text_links(path: String, dependencies: Dictionary) -> void:
	var extension := path.get_extension().to_lower()
	var source: String = script_text[path] if script_text.has(path) else FileAccess.get_file_as_string("res://" + path)
	for found in resource_literal.search_all(source):
		var target := resource_path(found.get_string(1).get_slice("::", 0), path)
		if files.has(target):
			dependencies[target] = true
	if extension in ["gd", "gdshader", "gdshaderinc"]:
		for found in relative_literal.search_all(source):
			var reference := found.get_string(1) if not found.get_string(1).is_empty() else found.get_string(2)
			var target := resource_path(reference, path)
			if files.has(target):
				dependencies[target] = true
	if extension == "cs" or extension == "gd":
		# Managed helper sources live in the assembly. Follow them for resource literals.
		for token in identifier.search_all(source):
			var name := token.get_string()
			for support: String in type_sources.get(name, []):
				var needs_script := support.ends_with(".gd") or (extension == "gd" and support.get_file() == name + ".cs")
				dependencies[support] = dependencies.get(support, false) or needs_script


func verify_closure(roots: Array[String]) -> String:
	for path in roots + included.keys():
		if not files.has(path):
			return "Missing Release entry resource: res://%s." % path
		parents[path] = ""
		required_in_pack[path] = true
	var queue: Array[String] = []
	queue.assign(parents.keys())
	var cursor := 0
	while cursor < queue.size():
		var path := queue[cursor]
		cursor += 1
		if path.ends_with(".cs") and not compiled.has(path):
			return "ExportRelease does not compile a Release script:\n%s" % reference_chain(path)
		var dependencies := {}
		var error := collect_links(path, dependencies)
		if not error.is_empty():
			return error + "\n" + reference_chain(path)
		for dependency: String in dependencies:
			if dependencies[dependency]:
				required_in_pack[dependency] = true
			if not parents.has(dependency):
				parents[dependency] = path
				queue.append(dependency)
	for path in required_in_pack:
		if excluded.has(path):
			return "'%s' removes a Release dependency:\n%s" % [excluded[path], reference_chain(path)]
	return ""


func collect_links(path: String, dependencies: Dictionary) -> String:
	var extension := path.get_extension().to_lower()
	var imported := files.has(path + ".import")
	if extension in PACKED_TYPES or imported:
		var error := collect_engine_links(path, dependencies)
		if not error.is_empty():
			return error
	if extension in TEXT_TYPES:
		collect_text_links(path, dependencies)
	if imported:
		collect_text_links(path + ".import", dependencies)
	return ""


func reference_chain(path: String) -> String:
	var chain := PackedStringArray()
	while not path.is_empty():
		chain.append("res://" + path)
		path = parents[path]
	chain.reverse()
	return " -> ".join(chain)


func print_statistics() -> void:
	var counts := {}
	var sizes := {}
	for path in excluded:
		var extension := path.get_extension().to_lower()
		if extension in MEASURED_TYPES:
			counts[extension] = counts.get(extension, 0) + 1
			sizes[extension] = sizes.get(extension, 0) + FileAccess.get_size("res://" + path)
	print("%s: %s scanned files, %s reachable, %s include_filter matches, 0 dependency conflicts." \
		% [PRESET, files.size(), parents.size(), included.size()])
	var total_files := 0
	var total_bytes := 0
	for extension: String in MEASURED_TYPES:
		var count: int = counts.get(extension, 0)
		var bytes: int = sizes.get(extension, 0)
		total_files += count
		total_bytes += bytes
		print("  .%s: %s files, %s source bytes" % [extension, count, bytes])
	print("Total: %s measured resources, %s source bytes (%s excluded files)." \
		% [total_files, total_bytes, excluded.size()])
'@

$probePath = Join-Path ([IO.Path]::GetTempPath()) ('watcher-export-excludes-{0}.gd' -f [guid]::NewGuid())
$compilePath = [IO.Path]::ChangeExtension($probePath, '.txt')
[IO.File]::WriteAllText($probePath, $probe, [Text.UTF8Encoding]::new($false))

Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    $items = & dotnet msbuild watcher.csproj -nologo -p:Configuration=ExportRelease -getItem:Compile
    if ($LASTEXITCODE -ne 0) { throw 'Cannot evaluate ExportRelease compile items.' }
    $sources = (($items -join "`n") | ConvertFrom-Json).Items.Compile | ForEach-Object { $_.Identity.Replace('\', '/') }
    [IO.File]::WriteAllText($compilePath, ($sources -join "`n"), [Text.UTF8Encoding]::new($false))
    & .\tools\godot.ps1 --headless --script $probePath '--' $compilePath
    exit $LASTEXITCODE
} finally {
    Pop-Location
    [IO.File]::Delete($probePath)
    [IO.File]::Delete($compilePath)
}
