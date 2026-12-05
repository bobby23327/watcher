#nullable enable
using System;
using System.Collections.Generic;
using Godot;

internal sealed class EvacuationSideHints
{
    private readonly HashSet<string> _shownOnce = new(StringComparer.Ordinal);
    private readonly Action<SideNoticeKind, string> _emit;

    internal EvacuationSideHints(Action<SideNoticeKind, string> emit) =>
        _emit = emit ?? throw new ArgumentNullException(nameof(emit));

    internal void Reset() => _shownOnce.Clear();

    internal void EmitTask(string key, bool showOnce = true)
    {
        if (showOnce && !_shownOnce.Add(key)) return;
        _emit(SideNoticeKind.Task, FormatControls(UiText.Label(key)));
    }

    internal void EmitTip(string key, bool showOnce = true)
    {
        if (showOnce && !_shownOnce.Add(key)) return;
        _emit(SideNoticeKind.Tip, FormatControls(UiText.Label(key)));
    }

    internal void EmitTaskRaw(string text) => _emit(SideNoticeKind.Task, text);

    internal static string FormatControls(string template)
    {
        if (template.IndexOf('{') < 0) return template;
        var device = BindingDevice.KeyboardMouse;
        return template
            .Replace("{forward}", KeyLabel("survey_forward", device, "W"), StringComparison.Ordinal)
            .Replace("{back}", KeyLabel("survey_back", device, "S"), StringComparison.Ordinal)
            .Replace("{left}", KeyLabel("survey_left", device, "A"), StringComparison.Ordinal)
            .Replace("{right}", KeyLabel("survey_right", device, "D"), StringComparison.Ordinal)
            .Replace("{fast}", KeyLabel("survey_fast", device, "Shift"), StringComparison.Ordinal)
            .Replace("{interact}", KeyLabel(ControlCatalog.Interact, device, "F"), StringComparison.Ordinal)
            .Replace("{beacon}", KeyLabel("voyage_beacon", device, "B"), StringComparison.Ordinal)
            .Replace("{inspect}", KeyLabel(ControlCatalog.Inspect, device, "Tab"), StringComparison.Ordinal)
            .Replace("{use_left}", KeyLabel(ControlCatalog.UseLeft, device, "LMB"), StringComparison.Ordinal)
            .Replace("{use_right}", KeyLabel(ControlCatalog.UseRight, device, "RMB"), StringComparison.Ordinal)
            .Replace("{helm_press}", KeyLabel(ControlCatalog.HelmPress, device, "LMB"), StringComparison.Ordinal);
    }

    private static string KeyLabel(string action, BindingDevice device, string fallback) =>
        ControlPrompt.For(action, device) ?? fallback;
}
