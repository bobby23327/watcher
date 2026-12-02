extends SceneTree

func _initialize():
    var args := OS.get_cmdline_user_args()
    if args.size() != 2:
        push_error("Pass the fixture directory and output PCK.")
        quit(2)
        return
    var packer := PCKPacker.new()
    var status := packer.pck_start(args[1])
    if status == OK:
        status = _add_tree(packer, args[0], "")
    if status == OK:
        status = packer.flush()
    if status != OK:
        push_error("Unable to build the Canvas fixture PCK: %d" % status)
    quit(status)

func _add_tree(packer: PCKPacker, source: String, relative: String) -> Error:
    var base := source.path_join(relative)
    for name in DirAccess.get_files_at(base):
        var path := relative.path_join(name)
        var status := packer.add_file("res://" + path, source.path_join(path))
        if status != OK:
            return status
    for folder in DirAccess.get_directories_at(base):
        if folder.begins_with("."):
            continue
        var status := _add_tree(packer, source, relative.path_join(folder))
        if status != OK:
            return status
    return OK
