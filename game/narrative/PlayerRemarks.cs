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
        if (_explicitCatalog == null && !ReferenceEquals(_boundCatalog, InvestigationJournal.ActiveCatalog))
            Bind(InvestigationJournal.ActiveCatalog);
        if (!_rotations.TryGetValue(kind, out var rotation))
        {
            if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            throw new InvalidOperationException($"The narrative catalog has no remarks for '{kind}'.");
        }
        if (_activeSeconds < rotation.ReadyAt) return false;
        var group = rotation.Group;
        var line = SelectLine(group, group.CalmLines[rotation.NextLine], tension);
        int nextLine = (rotation.NextLine + 1) % group.CalmLines.Length;
        _rotations[kind] = new(group, _activeSeconds + group.CooldownSeconds, nextLine);
        Emitted?.Invoke(new(kind, line.Id, line.TextKey, line.TransmissionId));
        return true;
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
