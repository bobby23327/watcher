$PatrolAuditSchema = 2
$PatrolTrialSchema = 1
$PatrolTrialLabels = @('A1', 'B1', 'B2', 'A2')
$PatrolObserverIntervalMs = 500
$PatrolMaximumObserverIntervalMs = 3 * $PatrolObserverIntervalMs
$PatrolForeignGpuBusyMs = 0.05
$PatrolForeignCpuBusyMs = 60.0
$PatrolMinimumFrames = 100
$PatrolFrameWindowAllowanceMs = 25.0
$PatrolFrameWindowAllowanceFraction = 0.01
$PatrolSettledEyeToleranceMeters = 0.02
$PatrolCaptureHourTolerance = 0.05
$PatrolObserverMeasuredFields = @('target_gpu_ms', 'gpu_ms', 'cpu_ms', 'external_gpu_ms', 'desktop_gpu_ms', 'unknown_gpu_ms')
$PatrolObserverColumns = @('run_id', 'target_pid', 'start_ms', 'end_ms', 'target_gpu_ms', 'gpu_ms', 'cpu_ms',
    'new_godot_process', 'busy', 'external_gpu_ms', 'desktop_gpu_ms', 'unknown_gpu_ms')
$PatrolBuildArtifactKeys = @('executable', 'launcher', 'assembly', 'domain_assembly')
$PatrolStringSetupFields = @('cpu', 'device', 'device_vendor', 'adapter_api', 'engine_version', 'driver', 'renderer',
    'fixture', 'scene', 'scenario', 'size', 'internal_size', 'paint_profile', 'cache_policy')
$PatrolNumberSetupFields = @('weather', 'start_hour', 'seed', 'scale', 'scale_mode', 'msaa', 'screen_space_aa',
    'mesh_lod_threshold', 'vsync', 'max_fps', 'warmup_frames', 'rate', 'physics_ticks_per_second', 'switch_frame',
    'camera_fov', 'camera_near', 'camera_far')
$PatrolBooleanSetupFields = @('debug_build', 'taa', 'hdr_2d', 'occlusion_culling', 'fixed_frame_clock')
$PatrolReplaySetupFields = $PatrolStringSetupFields + $PatrolNumberSetupFields + $PatrolBooleanSetupFields + @('adapter_driver')

function Test-PatrolForeignGodotActivity([double] $GpuMs, [double] $CpuMs, [bool] $NewProcess) {
    return $NewProcess -or $GpuMs -gt $PatrolForeignGpuBusyMs -or $CpuMs -gt $PatrolForeignCpuBusyMs
}

function ConvertTo-PatrolActivityRow($Sample, [string] $RunId, [int] $TargetId) {
    $row = [ordered]@{ run_id = $RunId; target_pid = $TargetId; start_ms = $Sample.start_ms; end_ms = $Sample.end_ms;
        target_gpu_ms = 0.0; gpu_ms = 0.0; cpu_ms = 0.0; new_godot_process = $false; busy = $false;
        external_gpu_ms = 0.0; desktop_gpu_ms = 0.0; unknown_gpu_ms = 0.0 }
    foreach ($activity in $Sample.activity) {
        if ($activity.pid -eq $TargetId) { $row.target_gpu_ms += $activity.gpu_ms }
        elseif ($activity.godot) {
            $row.gpu_ms += $activity.gpu_ms
            $row.cpu_ms += $activity.cpu_ms
            $row.new_godot_process = $row.new_godot_process -or $activity.new_process
        } elseif ($activity.name -in 'dwm', 'System', 'Idle') { $row.desktop_gpu_ms += $activity.gpu_ms }
        elseif ($activity.name) { $row.external_gpu_ms += $activity.gpu_ms }
        else { $row.unknown_gpu_ms += $activity.gpu_ms }
    }
    $row.busy = Test-PatrolForeignGodotActivity $row.gpu_ms $row.cpu_ms $row.new_godot_process
    foreach ($field in $PatrolObserverMeasuredFields) {
        $row[$field] = $row[$field].ToString('R', [Globalization.CultureInfo]::InvariantCulture)
    }
    return [pscustomobject]$row
}
