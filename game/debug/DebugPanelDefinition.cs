using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct DebugPanelId
{
    internal DebugPanelId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    internal string Value { get; }
}

internal enum DebugPanelGroup { Environment, Render, Camera, Diagnostics }
internal enum DebugPanelAccess { LiveWorld, DuringRestore }

internal sealed record DebugSearchEntry(string Target, string Title, string Aliases);

internal sealed record DebugPanelDefinition(
    DebugPanelId Id, DebugPanelGroup Group, string Title, DebugPanelAccess Access,
    IReadOnlyList<DebugSearchEntry> SearchEntries, Func<VBoxContainer, DebugPanelView> Build);

internal sealed record DebugPanelView(
    VBoxContainer Body, Action Refresh, Func<bool> DismissPopup = null, Action<bool> SetActive = null);

internal sealed record DebugConsoleState(Func<bool> IsLoading, Func<string> CameraTitle, IslandClock Clock, Weather Weather);

internal sealed class DebugPanelActions(Func<bool> canApply, Action<string, bool> report)
{
    internal bool CanApply() => canApply();

    internal void Report(string message, bool failed = false) => report(message, failed);

    internal void Apply(string message, Action apply)
    {
        if (!CanApply()) return;
        apply();
        Report(message);
    }
}
