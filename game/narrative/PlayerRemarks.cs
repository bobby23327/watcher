#nullable enable
using System;
using System.Collections.Generic;
using Watcher.Domain.Investigation;
using Watcher.Domain.Keeper;

internal enum PlayerRemarkKind
{
    VoyageBoundary = 1,
    MagneticAnomaly = 2,
    DeadCalm = 3,
    CloudWall = 4,
    WaveSlam = 5,
    BilgeWater = 6,
    ShallowWater = 7,
    EngineStall = 8,
    AnchorOp = 9,
    WeatherShift = 10,
    NearThunder = 11,
    ShelterTransition = 12,
    DarknessLight = 13,
    WaterCold = 14,
    InjuryVitals = 15,
    PhysicalExertion = 16,
    SolitudeDuty = 17,
    LeviathanCall = 18,
    LeviathanBreach = 19,
    LeviathanAttack = 20,
    LeviathanStalk = 21,
    LeviathanDeter = 22,
    LeviathanEscape = 23,
    RogueWave = 24,
    Whirlpool = 25,
    FieldGear = 26,
}

internal readonly record struct PlayerRemark(PlayerRemarkKind Kind, string LineId, string TranslationKey, string? TransmissionId = null);

internal sealed class PlayerRemarks
{
    private const float HighTension = .65f;
    private static readonly PlayerRemarkKind[] Kinds = Enum.GetValues<PlayerRemarkKind>();
    private readonly record struct Rotation(RemarkGroupDefinition Group, double ReadyAt, int NextLine);
    private readonly NarrativeCatalog? _explicitCatalog;
    private readonly Dictionary<PlayerRemarkKind, Rotation> _rotations = new(Kinds.Length);
    private NarrativeCatalog _boundCatalog = null!;
    private double _activeSeconds;

    internal event Action<PlayerRemark>? Emitted;

    internal PlayerRemarks(NarrativeCatalog? catalog = null)
    {
        _explicitCatalog = catalog;
        Bind(catalog ?? InvestigationJournal.ActiveCatalog);
    }

    private void Bind(NarrativeCatalog catalog)
    {
        _boundCatalog = catalog;
        foreach (var kind in Kinds)
        {
            if (!catalog.RemarkGroups.TryGetValue(kind.ToString(), out var group))
            {
                _rotations.Remove(kind);
                continue;
            }
            if (_rotations.TryGetValue(kind, out var existing))
                _rotations[kind] = new(group, existing.ReadyAt, existing.NextLine % group.CalmLines.Length);
            else
                _rotations.Add(kind, new(group, 0d, 0));
        }
    }

    internal void Advance(double activeSeconds)
    {
        double next = _activeSeconds + activeSeconds;
        if (activeSeconds < 0d || !double.IsFinite(next))
            throw new ArgumentOutOfRangeException(nameof(activeSeconds));
        _activeSeconds = next;
    }

    internal bool TryEmit(PlayerRemarkKind kind, TensionReading tension = default)
    {
        var rotation = RequireRotation(kind);
        if (_activeSeconds < rotation.ReadyAt) return false;
        var group = rotation.Group;
        var line = SelectLine(group, group.CalmLines[rotation.NextLine], tension);
        CommitEmit(kind, rotation, line, (rotation.NextLine + 1) % group.CalmLines.Length);
        return true;
    }

    internal bool TryEmitLine(PlayerRemarkKind kind, string textKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        var rotation = RequireRotation(kind);
        var line = RequireLine(rotation.Group, textKey);
        if (_activeSeconds < rotation.ReadyAt) return false;
        CommitEmit(kind, rotation, line, rotation.NextLine);
        return true;
    }

    internal bool TryEmitFrom(PlayerRemarkKind kind, ReadOnlySpan<string> candidateTextKeys)
    {
        if (candidateTextKeys.IsEmpty)
            throw new ArgumentException("At least one candidate text key is required.", nameof(candidateTextKeys));
        var rotation = RequireRotation(kind);
        // Validate every candidate eagerly so typos fail fast even during cooldown.
        for (int i = 0; i < candidateTextKeys.Length; i++) RequireLine(rotation.Group, candidateTextKeys[i]);
        if (_activeSeconds < rotation.ReadyAt) return false;
        int picked = rotation.NextLine % candidateTextKeys.Length;
        var line = RequireLine(rotation.Group, candidateTextKeys[picked]);
        CommitEmit(kind, rotation, line, (picked + 1) % candidateTextKeys.Length);
        return true;
    }

    private Rotation RequireRotation(PlayerRemarkKind kind)
    {
        if (_explicitCatalog == null && !ReferenceEquals(_boundCatalog, InvestigationJournal.ActiveCatalog))
            Bind(InvestigationJournal.ActiveCatalog);
        if (!_rotations.TryGetValue(kind, out var rotation))
        {
            if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            throw new InvalidOperationException($"The narrative catalog has no remarks for '{kind}'.");
        }
        return rotation;
    }

    private void CommitEmit(PlayerRemarkKind kind, Rotation rotation, RemarkLineDefinition line, int nextLine)
    {
        _rotations[kind] = new(rotation.Group, _activeSeconds + rotation.Group.CooldownSeconds, nextLine);
        Emitted?.Invoke(new(kind, line.Id, line.TextKey, line.TransmissionId));
    }

    private static RemarkLineDefinition RequireLine(RemarkGroupDefinition group, string textKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        foreach (var line in group.CalmLines)
            if (string.Equals(line.TextKey, textKey, StringComparison.Ordinal)) return line;
        if (group.InjuredLine is { } injured && string.Equals(injured.TextKey, textKey, StringComparison.Ordinal)) return injured;
        if (group.StoryUrgentLine is { } urgent && string.Equals(urgent.TextKey, textKey, StringComparison.Ordinal)) return urgent;
        throw new InvalidOperationException($"Remark group '{group.Kind}' does not contain text key '{textKey}'.");
    }

    private static RemarkLineDefinition SelectLine(RemarkGroupDefinition group, RemarkLineDefinition calm, TensionReading tension)
    {
        if (tension.Level < HighTension) return calm;
        return tension.DominantSource switch
        {
            TensionSource.Injury => group.InjuredLine ?? calm,
            TensionSource.Story => group.StoryUrgentLine ?? calm,
            TensionSource.WaterEntry => group.StoryUrgentLine ?? group.InjuredLine ?? calm,
            _ => calm,
        };
    }
}
