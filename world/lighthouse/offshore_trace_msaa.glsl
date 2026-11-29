#[compute]
#version 450
// Integrate the pupil and offshore shaft up to the nearest covered depth sample.
#define OFFSHORE_MULTISAMPLE_DEPTH
// List dependencies here because the compute importer expands one level of includes.
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/lighthouse/offshore_trace.gdshaderinc"
