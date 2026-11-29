#[compute]
#version 450
// Use the nearest covered depth sample at a wave silhouette in the transparent pass.
#define OFFSHORE_MULTISAMPLE_DEPTH
// List dependencies here because the compute importer expands one level of includes.
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/lighthouse/offshore_trace.gdshaderinc"
