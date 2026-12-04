function Resolve-WatcherGameExecutable([string] $Executable) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Executable)
    if ([IO.Path]::GetExtension($path) -ne '.exe') {
        throw [ArgumentException]::new('Supply a Windows watcher executable.', 'Executable')
    }
    if (-not [IO.File]::Exists($path)) { throw [IO.FileNotFoundException]::new("Game executable is missing: $path", $path) }
    return $path
}
