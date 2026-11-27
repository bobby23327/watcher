using Godot;
using System;
using System.Runtime.CompilerServices;

internal sealed class Viewport3DSuspension
{
    private sealed class State
    {
        internal bool OriginallyDisabled;
        internal int Owners;
    }

    private static readonly ConditionalWeakTable<Viewport, State> Suspended = new();
    // Holders are reused when a submerged camera periodically refreshes the air pass.
    private Viewport _viewport;

    internal void Suspend(Viewport viewport)
    {
        if (!GodotObject.IsInstanceValid(viewport))
            throw new ArgumentException("Cannot suspend rendering of an invalid viewport.", nameof(viewport));
        if (viewport == _viewport) return;
        if (_viewport != null)
            throw new InvalidOperationException("The previous viewport suspension must be resumed first.");
        var state = Suspended.GetValue(viewport, static _ => new State());
        if (state.Owners++ == 0)
        {
            state.OriginallyDisabled = viewport.Disable3D;
            viewport.Disable3D = true;
        }
        _viewport = viewport;
    }

    internal void Resume()
    {
        if (_viewport == null) return;
        var viewport = _viewport;
        _viewport = null;
        if (!Suspended.TryGetValue(viewport, out var state) || state.Owners <= 0)
            throw new InvalidOperationException("The viewport suspension was released without an owner.");
        if (--state.Owners == 0 && GodotObject.IsInstanceValid(viewport))
            viewport.Disable3D = state.OriginallyDisabled;
    }
}
