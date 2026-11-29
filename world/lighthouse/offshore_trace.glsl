#[compute]
#version 450
// The resolved air-ray endpoint includes the wave surface written in the transparent pass.
// List dependencies here because the compute importer expands one level of includes.
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/lighthouse/offshore_trace.gdshaderinc"
