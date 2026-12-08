#[versions]
tile = "#define COLOR_MOMENTS";
paired = "#define COLOR_MOMENTS\n#define PAIRED_WINDOWS";
strip = "#define COLOR_MOMENTS\n#define STRIP_WINDOWS";

#[compute]
#version 450
VERSION_DEFINES
#ifdef STRIP_WINDOWS
#include "res://world/materials/oil_paint/quadrant_strips.gdshaderinc"
#else
#include "res://world/materials/oil_paint/quadrant_windows.gdshaderinc"
#endif
