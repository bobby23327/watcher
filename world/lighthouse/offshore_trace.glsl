#[compute]
#version 450
// Integrate the storm core and rain skirts against single-sample scene depth.
// List dependencies here because the compute importer expands one level of includes.
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/lighthouse/offshore_trace.gdshaderinc"
