function Resolve-WatcherGameExecutable([string] $Executable) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Executable)
    if ([IO.Path]::GetExtension($path) -ne '.exe') {
        throw [ArgumentException]::new('Supply a Windows watcher executable.', 'Executable')
    }
    if (-not [IO.File]::Exists($path)) { throw [IO.FileNotFoundException]::new("Game executable is missing: $path", $path) }
    return $path
}

function New-WatcherGameSlot {
    $pipeName = 'watcher.game-instance'
    $singleInstance = 1
    $defaultBufferSize = 0
    $direction = [IO.Pipes.PipeDirection]::InOut
    $mode = [IO.Pipes.PipeTransmissionMode]::Byte
    $options = [IO.Pipes.PipeOptions]::None
    # Godot inherits the handle through the Windows console wrapper, so killing the launcher alone cannot free the slot.
    $inheritance = [IO.HandleInheritability]::Inheritable
    if ($PSVersionTable.PSEdition -eq 'Desktop') {
        return [IO.Pipes.NamedPipeServerStream]::new($pipeName, $direction, $singleInstance, $mode, $options,
            $defaultBufferSize, $defaultBufferSize, $null, $inheritance)
    }

    $noAdditionalRights = [IO.Pipes.PipeAccessRights]0
    return [IO.Pipes.NamedPipeServerStreamAcl]::Create($pipeName, $direction, $singleInstance, $mode, $options,
        $defaultBufferSize, $defaultBufferSize, $null, $inheritance, $noAdditionalRights)
}

function Enter-WatcherGameSlot {
    $win32ErrorMask = 0xffff
    $pipeBusy = 231
    $retryMilliseconds = 200
    $reportedWait = $false
    while ($true) {
        try { return New-WatcherGameSlot }
        catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band $win32ErrorMask) -ne $pipeBusy) { throw }
            if (-not $reportedWait) {
                Write-Host 'Waiting for the local watcher game slot...'
                $reportedWait = $true
            }
        }
        Start-Sleep -Milliseconds $retryMilliseconds
    }
}

function Invoke-WatcherGameSlot([scriptblock] $Run) {
    $slot = Enter-WatcherGameSlot
    try { & $Run }
    finally { $slot.Dispose() }
}
