using Godot;
using System;

internal static class NodeSignal
{
    // Method names keep the native connection identifiable when Godot releases managed delegates for a reload.
    internal static void Connect(GodotObject source, StringName signal, Node target, StringName method)
    {
        var error = source.Connect(signal, new Callable(target, method));
        if (error != Error.Ok)
            throw new InvalidOperationException($"Cannot connect {signal} to {target.Name}.{method}: {error}.");
    }

    internal static void Disconnect(GodotObject source, StringName signal, Node target, StringName method)
    {
        var callback = new Callable(target, method);
        if (source.IsConnected(signal, callback)) source.Disconnect(signal, callback);
    }
}
