#nullable enable
using System;
using System.Collections.Generic;
using Watcher.Domain.Keeper;

internal enum PlayerRemarkKind { VoyageBoundary = 1, MagneticAnomaly = 2 }

internal readonly record struct PlayerRemark(PlayerRemarkKind Kind, string LineId, string TranslationKey);

internal sealed class PlayerRemarks
{
    private const double CooldownSeconds = 90d;
    private const float HighTension = .65f;
    private readonly record struct Line(string Id, string TranslationKey);
    private static readonly Line[] VoyageBoundaryLines =
    [
        new("voyage-boundary.01", "UI_KEEPER_REMARK_BOUNDARY_CALM"),
        new("voyage-boundary.02", "UI_KEEPER_REMARK_BOUNDARY_CALM_2"),
        new("voyage-boundary.03", "UI_KEEPER_REMARK_BOUNDARY_CALM_3"),
    ];
    private static readonly Line[] MagneticAnomalyLines =
    [
        // Reserved hook for future magnetic anomaly dialogue; empty TranslationKey suppresses UI subtitles until authored.
        new("magnetic-anomaly.01", ""),
        new("magnetic-anomaly.02", ""),
    ];
    private static readonly Line BoundaryInjured = new("voyage-boundary.injured", "UI_KEEPER_REMARK_BOUNDARY_HURT");
    private static readonly Line BoundaryUrgent = new("voyage-boundary.urgent", "UI_KEEPER_REMARK_BOUNDARY_STORY");
    private readonly Dictionary<PlayerRemarkKind, (double ReadyAt, int NextLine)> _rotations = new();
    private double _activeSeconds;

    internal event Action<PlayerRemark>? Emitted;

    internal void Advance(double activeSeconds)
    {
        double next = _activeSeconds + activeSeconds;
        if (activeSeconds < 0d || !double.IsFinite(next))
            throw new ArgumentOutOfRangeException(nameof(activeSeconds));
        _activeSeconds = next;
    }

    internal bool TryEmit(PlayerRemarkKind kind, TensionReading tension = default)
    {
        var lines = kind switch
        {
            PlayerRemarkKind.VoyageBoundary => VoyageBoundaryLines,
            PlayerRemarkKind.MagneticAnomaly => MagneticAnomalyLines,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        if (_rotations.TryGetValue(kind, out var rotation) && _activeSeconds < rotation.ReadyAt) return false;
        var line = SelectLine(kind, lines[rotation.NextLine], tension);
        var remark = new PlayerRemark(kind, line.Id, line.TranslationKey);
        _rotations[kind] = (_activeSeconds + CooldownSeconds, (rotation.NextLine + 1) % lines.Length);
        Emitted?.Invoke(remark);
        return true;
    }

    private static Line SelectLine(PlayerRemarkKind kind, Line calm, TensionReading tension)
    {
        if (tension.Level < HighTension) return calm;
        return (kind, tension.DominantSource) switch
        {
            (PlayerRemarkKind.VoyageBoundary, TensionSource.Injury) => BoundaryInjured,
            (PlayerRemarkKind.VoyageBoundary, TensionSource.Story) => BoundaryUrgent,
            _ => calm,
        };
    }
}
