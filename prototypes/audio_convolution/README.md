# Watcher room convolution comparison

This opt-in probe compares one 426.7 ms synthetic room impulse response against Godot's parameter reverb with Watcher's same dry stone step. The test project is staged below the worktree's ignored .godot folder. Its renderer and extension are separate from the Watcher project.

The native stereo wet path uses uniform partitioned FFT convolution at 48 kHz with a 512-sample hop. It delays the wet signal by one hop and leaves the dry signal immediate. Allocation and IR preparation happen when Godot instantiates the effect. Processing uses fixed buffers and a lock-free timing histogram. The impulse is a deterministic proxy for the comparison. Adoption requires a separate listening decision using the target space.

## Run

Use an x64 MSVC developer PowerShell with Windows SDK, CMake, Ninja, Python and the Watcher Godot .NET SDK. Download and extract the pinned [godot-cpp 10.0.0-stable](https://github.com/godotengine/godot-cpp/releases/tag/10.0.0-stable) source to an ignored local folder. The runner produces bindings from the installed engine API, including the audio-processing virtual.

From the worktree root, pass the upstream source path. The Godot launcher uses the repository's existing WATCHER_GODOT_DIRECTORY and WATCHER_GODOT_ENGINE_CACHE variables if set.

    & .\prototypes\audio_convolution\run.ps1 -GodotCppSource .godot\audio-convolution\deps\godot-cpp-10.0.0-stable

Supply -NinjaExecutable and -PythonExecutable to use explicit tool paths. To exercise export, supply -ReleaseTemplate with the path to the matching Windows x64 Release template executable. Add -AudioDriver WASAPI to run the pause test on a 48 kHz Windows endpoint.

## Evidence

The runner writes a build log, offline benchmark, captured impulse, paired stone-step WAV files and callback timing JSON below .godot/audio-convolution. The offline check verifies sample-accurate impulse tails in both channels and reports P99 for 2,400 Release blocks. Both drivers measure the callback frame count and check the captured reflection.

The WASAPI run verifies that the mixer still captures a sustained signal during a 50 ms main-thread delay. Dummy requests 4,096 frames at a time, about 85 ms at the configured rate, so its timing report leaves the pause test untested. [Godot 4.7.2 Dummy buffer](https://github.com/godotengine/godot/blob/4.7.2-stable/servers/audio/audio_driver_dummy.h)

On Windows build 20348 or later, add `-ProcessLoopback` to the WASAPI export run. It records the exported probe process through Windows audio engine loopback at 48 kHz and writes `release/loopback.wav` and `release/loopback.json`. The recorder requires four continuous seconds of the stereo 750 Hz probe tone spanning the pause, with no reported capture discontinuities. The capture covers application playback in Windows and leaves physical playback measurements to device testing. [Microsoft application loopback](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)
