#nullable enable
using System;
using System.Collections.Generic;

internal enum PlayerRemarkKind { VoyageBoundary = 1 }

internal readonly record struct PlayerRemark(PlayerRemarkKind Kind, string LineId);

internal sealed class PlayerRemarks
{
    private const double CooldownSeconds = 90d;
    private static readonly string[] VoyageBoundaryLines =
    [
        "voyage-boundary.01", "voyage-boundary.02", "voyage-boundary.03",
    ];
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

    internal bool TryEmit(PlayerRemarkKind kind)
    {
        var lines = kind switch
        {
            PlayerRemarkKind.VoyageBoundary => VoyageBoundaryLines,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        if (_rotations.TryGetValue(kind, out var rotation) && _activeSeconds < rotation.ReadyAt) return false;
        var remark = new PlayerRemark(kind, lines[rotation.NextLine]);
        _rotations[kind] = (_activeSeconds + CooldownSeconds, (rotation.NextLine + 1) % lines.Length);
        Emitted?.Invoke(remark);
        return true;
    }
}
