using Godot;
using System;

internal static class NativeAuditViewport
{
    private const string Source = "WATCHER_NATIVE_AUDIT_1440";
    private static readonly Vector2I Size = new(2560, 1440);

    private static bool Requested => System.Environment.GetEnvironmentVariable(Source) == "1";

    internal static void Configure(Window window)
    {
        if (!Requested) return;
        window.Mode = Window.ModeEnum.Windowed;
        window.Borderless = true;
        window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        window.Size = Size;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
    }

    internal static void Verify(Window window)
    {
        if (!Requested) return;
        Vector2 target = window.GetTexture().GetSize();
        if (target != (Vector2)Size || window.Scaling3DScale != 1f || window.Msaa3D != Viewport.Msaa.Msaa2X)
            throw new InvalidOperationException($"Expected native {Size} with 2x MSAA. " +
                $"Got {target}, scale {window.Scaling3DScale}, MSAA {window.Msaa3D}.");
        GD.Print($"Native audit target {target}, scale={window.Scaling3DScale}, {window.Msaa3D}, HDR2D={window.UseHdr2D}.");
    }
}
