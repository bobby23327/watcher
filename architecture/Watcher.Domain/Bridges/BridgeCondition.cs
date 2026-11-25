using System;
using System.Collections.Generic;

namespace Watcher.Domain.Bridges;

public enum HandrailSide { Left, Right }
public readonly record struct HandrailBreak(float Position, HandrailSide Side);
public readonly record struct HandrailSpan(int Bay, HandrailSide Side);
public readonly record struct PlankAddress(int Bay, int Plank);

public sealed class BridgeCondition
{
    private readonly Dictionary<HandrailSpan, int> _breakIndices;
    private readonly HashSet<PlankAddress> _worn;
    public IReadOnlyList<HandrailSpan> Breaks { get; }

    private BridgeCondition(List<HandrailSpan> spans, Dictionary<HandrailSpan, int> indices, HashSet<PlankAddress> worn)
    {
        Breaks = spans.AsReadOnly();
        _breakIndices = indices;
        _worn = worn;
    }

    public static BridgeCondition Compile(int bays, int planksPerBay, IEnumerable<HandrailBreak> breaks, IEnumerable<PlankAddress> worn)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bays, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(planksPerBay, 1);
        ArgumentNullException.ThrowIfNull(breaks);
        ArgumentNullException.ThrowIfNull(worn);
        var spans = new List<HandrailSpan>();
        var indices = new Dictionary<HandrailSpan, int>();
        foreach (var damage in breaks)
        {
            var span = Resolve(damage, bays);
            if (!indices.TryAdd(span, spans.Count)) throw new ArgumentException($"Repeated handrail break at {span}.", nameof(breaks));
            spans.Add(span);
        }
        var boards = new HashSet<PlankAddress>();
        foreach (var address in worn)
        {
            if (address.Bay < 0 || address.Bay >= bays || address.Plank < 0 || address.Plank >= planksPerBay)
                throw new ArgumentOutOfRangeException(nameof(worn), address, "Worn plank is outside the deck.");
            if (!boards.Add(address)) throw new ArgumentException($"Repeated worn plank at {address}.", nameof(worn));
        }
        return new BridgeCondition(spans, indices, boards);
    }

    private static HandrailSpan Resolve(HandrailBreak damage, int bays)
    {
        if (!float.IsFinite(damage.Position) || damage.Position < 0 || damage.Position > 1 || !Enum.IsDefined(damage.Side))
            throw new ArgumentOutOfRangeException(nameof(damage), damage, "Expected a normalized position and a handrail side.");
        // Landing bays are fixed to their moorings. A break resolves to the nearest suspension bay.
        int bay = Math.Clamp((int)MathF.Round(damage.Position * bays), 1, bays - 2);
        return new HandrailSpan(bay, damage.Side);
    }

    public bool TryGetBreak(HandrailSpan span, out int index) => _breakIndices.TryGetValue(span, out index);
    public bool IsWorn(PlankAddress plank) => _worn.Contains(plank);
}
