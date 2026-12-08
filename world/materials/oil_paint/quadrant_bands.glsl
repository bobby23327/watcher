#[versions]
horizontal = "#define BANDED_STRIPS";
horizontal_color = "#define BANDED_STRIPS\n#define COLOR_MOMENTS";
vertical = "#define BANDED_STRIPS\n#define VERTICAL_STRIP";
vertical_color = "#define BANDED_STRIPS\n#define VERTICAL_STRIP\n#define COLOR_MOMENTS";
wide_vertical = "#define BANDED_STRIPS\n#define VERTICAL_STRIP\n#define WIDE_VERTICAL";
wide_vertical_color = "#define BANDED_STRIPS\n#define VERTICAL_STRIP\n#define WIDE_VERTICAL\n#define COLOR_MOMENTS";
tile = "#define BANDED_TILE";
tile_color = "#define BANDED_TILE\n#define COLOR_MOMENTS";
paired = "#define BANDED_TILE\n#define PAIRED_WINDOWS";
paired_color = "#define BANDED_TILE\n#define PAIRED_WINDOWS\n#define COLOR_MOMENTS";

#[compute]
#version 450
VERSION_DEFINES
// Banded tiles use the snapshot, since paint can already have changed earlier bands.
#ifdef BANDED_TILE
#include "res://world/materials/oil_paint/quadrant_windows.gdshaderinc"
#else
#include "res://world/materials/oil_paint/quadrant_strips.gdshaderinc"
#endif
