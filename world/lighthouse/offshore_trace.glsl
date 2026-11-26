#[compute]
#version 450
// Single-sample scene depth for viewports with MSAA disabled.
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
#include "res://world/lighthouse/beam_path.gdshaderinc"
#include "res://world/lighthouse/offshore_trace.gdshaderinc"
