#[versions]
tile = "#define COLOR_MOMENTS";
paired = "#define COLOR_MOMENTS\n#define PAIRED_WINDOWS";

#[compute]
#version 450
VERSION_DEFINES
#include "res://world/materials/oil_paint/quadrant_windows.gdshaderinc"
