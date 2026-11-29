using Godot;

internal static class AcousticPlayback
{
    internal const float StressRate = 8f;

    // Headless tests can select a real driver to exercise the game mix without starting the renderer.
    internal static bool Enabled => DisplayServer.GetName() != "headless" || AudioServer.GetDriverName() != "Dummy";
}
