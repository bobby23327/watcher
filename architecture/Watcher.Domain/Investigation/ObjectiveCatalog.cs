#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Watcher.Domain.Investigation;

public sealed record ObjectiveStepDefinition(
    string Id,
    string Phase,
    string? ParentId,
    string? FactId,
    int Order,
    string ZhCn,
    string En,
    string Notes)
{
    public string ResolveText(string? locale)
    {
        string normalized = TransmissionDefinition.NormalizeLocale(locale);
        return normalized.Length == 0 || normalized.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? ZhCn : En;
    }
}

public sealed record ObjectiveGroupDefinition(
    ObjectiveStepDefinition Primary,
    ImmutableArray<ObjectiveStepDefinition> SubSteps);

public sealed class ObjectiveCatalog
{
    private static readonly string[] RequiredColumns = ["id", "phase", "parent_id", "fact_id", "order", "zh_CN", "en", "notes"];

    public ImmutableDictionary<string, ObjectiveStepDefinition> Entries { get; }
    public ImmutableDictionary<string, ObjectiveGroupDefinition> ByPhase { get; }
    public ImmutableArray<ObjectiveGroupDefinition> OrderedGroups { get; }

    private ObjectiveCatalog(
        ImmutableDictionary<string, ObjectiveStepDefinition> entries,
        ImmutableArray<ObjectiveGroupDefinition> orderedGroups)
    {
        Entries = entries;
        ByPhase = orderedGroups.ToImmutableDictionary(group => group.Primary.Phase, StringComparer.Ordinal);
        OrderedGroups = orderedGroups;
    }

    public bool TryGetPhase(string phase, [NotNullWhen(true)] out ObjectiveGroupDefinition? group) =>
        ByPhase.TryGetValue(phase, out group);

    public ObjectiveGroupDefinition RequirePhase(string phase) => ByPhase[phase];

    public bool TryGetEntry(string id, [NotNullWhen(true)] out ObjectiveStepDefinition? entry) =>
        Entries.TryGetValue(id, out entry);

    public ObjectiveStepDefinition RequireEntry(string id) => Entries[id];

    public static ObjectiveCatalog ParseCsv(
        string csvContent,
        IReadOnlySet<string>? knownPhases = null,
        IReadOnlySet<string>? knownFactIds = null)
    {
        ArgumentNullException.ThrowIfNull(csvContent);
        if (csvContent.StartsWith('\uFEFF')) csvContent = csvContent[1..];
        csvContent = csvContent.TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(csvContent)) throw new InvalidDataException("Objective CSV is empty.");

        var entries = ReadEntries(csvContent, knownPhases, knownFactIds);
        return new(entries, BuildGroups(entries));
    }

    private static ImmutableDictionary<string, ObjectiveStepDefinition> ReadEntries(
        string csv, IReadOnlySet<string>? knownPhases, IReadOnlySet<string>? knownFactIds)
    {
        int offset = 0;
        var columns = IndexHeader(ReadRow(csv, ref offset, 1));
        var entries = ImmutableDictionary.CreateBuilder<string, ObjectiveStepDefinition>(StringComparer.Ordinal);
        for (int rowNumber = 2; offset < csv.Length; rowNumber++)
        {
            var row = ReadRow(csv, ref offset, rowNumber);
            if (row.Count != columns.Count)
                throw new InvalidDataException($"Objective CSV row {rowNumber} has the wrong column count (expected {columns.Count}, got {row.Count}).");

            var entry = ReadEntry(row, columns, rowNumber, knownPhases, knownFactIds);
            if (!entries.TryAdd(entry.Id, entry))
                throw new InvalidDataException($"Duplicate objective id '{entry.Id}' at CSV row {rowNumber}.");
        }
        return entries.ToImmutable();
    }

    private static Dictionary<string, int> IndexHeader(List<string> header)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < header.Count; index++)
        {
            string name = header[index].Trim();
            if (!columns.TryAdd(name, index))
                throw new InvalidDataException($"Objective CSV has duplicate header column '{name}'.");
        }

        foreach (string column in RequiredColumns)
            if (!columns.ContainsKey(column))
                throw new InvalidDataException($"Objective CSV is missing required header column '{column}'.");
        return columns;
    }

    private static ObjectiveStepDefinition ReadEntry(
        List<string> row, Dictionary<string, int> columns, int rowNumber,
        IReadOnlySet<string>? knownPhases, IReadOnlySet<string>? knownFactIds)
    {
        string context = $"Objective CSV row {rowNumber}";
        string id = RequireText(row[columns["id"]], "id", context);
        string phase = RequireText(row[columns["phase"]], "phase", context);
        if (knownPhases is not null && !knownPhases.Contains(phase))
            throw new InvalidDataException($"{context} refers to unknown phase '{phase}'.");

        string? parentId = NullIfEmpty(row[columns["parent_id"]]);
        string? factId = NullIfEmpty(row[columns["fact_id"]]);
        if (factId is not null && knownFactIds is not null && !knownFactIds.Contains(factId))
            throw new InvalidDataException($"{context} refers to unknown fact_id '{factId}'.");

        string orderText = row[columns["order"]].Trim();
        if (!int.TryParse(orderText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int order) || order < 1)
            throw new InvalidDataException($"{context} requires a positive integer 'order', got '{orderText}'.");

        string zhCn = RequireText(row[columns["zh_CN"]], "zh_CN", context);
        string en = RequireText(row[columns["en"]], "en", context);
        return new(id, phase, parentId, factId, order, zhCn, en, row[columns["notes"]].Trim());
    }

    private static string RequireText(string value, string column, string context) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidDataException($"{context} requires '{column}'.") : value.Trim();

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ImmutableArray<ObjectiveGroupDefinition> BuildGroups(ImmutableDictionary<string, ObjectiveStepDefinition> entries)
    {
        var primaries = new Dictionary<string, ObjectiveStepDefinition>(StringComparer.Ordinal);
        foreach (var entry in entries.Values)
            if (entry.ParentId is null && !primaries.TryAdd(entry.Phase, entry))
                throw new InvalidDataException($"Phase '{entry.Phase}' has multiple primary objectives.");
        if (primaries.Count == 0) throw new InvalidDataException("Objective CSV requires at least one primary objective.");

        var childrenByParent = entries.Values.Where(entry => entry.ParentId is not null)
            .ToLookup(entry => entry.ParentId!, StringComparer.Ordinal);
        foreach (var children in childrenByParent)
            ValidateChildren(entries, children);

        return SortSteps(primaries.Values)
            .Select(primary => new ObjectiveGroupDefinition(primary, SortSteps(childrenByParent[primary.Id]).ToImmutableArray()))
            .ToImmutableArray();
    }

    private static void ValidateChildren(
        ImmutableDictionary<string, ObjectiveStepDefinition> entries, IGrouping<string, ObjectiveStepDefinition> children)
    {
        string parentId = children.Key;
        if (!entries.TryGetValue(parentId, out var parent))
            throw new InvalidDataException($"Objective parent_id '{parentId}' does not exist.");
        if (parent.ParentId == parentId)
            throw new InvalidDataException($"Objective '{parentId}' cannot be its own parent.");
        if (parent.ParentId is not null)
            throw new InvalidDataException($"Objective parent_id '{parentId}' must reference a primary objective.");

        var factIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in children)
        {
            if (!string.Equals(child.Phase, parent.Phase, StringComparison.Ordinal))
                throw new InvalidDataException($"Objective '{child.Id}' phase '{child.Phase}' does not match parent phase '{parent.Phase}'.");
            if (string.IsNullOrWhiteSpace(child.FactId))
                throw new InvalidDataException($"Sub-step '{child.Id}' requires a fact_id.");
            if (!factIds.Add(child.FactId))
                throw new InvalidDataException($"Duplicate sub-step fact_id '{child.FactId}' under objective '{parentId}'.");
        }
    }

    private static IOrderedEnumerable<ObjectiveStepDefinition> SortSteps(IEnumerable<ObjectiveStepDefinition> steps) =>
        steps.OrderBy(step => step.Order).ThenBy(step => step.Id, StringComparer.Ordinal);

    private static List<string> ReadRow(string csv, ref int offset, int rowNumber)
    {
        var row = new List<string>();
        while (true)
        {
            row.Add(ReadField(csv, ref offset, rowNumber));
            if (offset == csv.Length) return row;

            char separator = csv[offset++];
            if (separator == ',') continue;
            if (separator is not ('\r' or '\n'))
                throw new InvalidDataException($"Objective CSV row {rowNumber} has unexpected text after a quoted field.");
            if (separator == '\r' && offset < csv.Length && csv[offset] == '\n') offset++;
            return row;
        }
    }

    private static string ReadField(string csv, ref int offset, int rowNumber)
    {
        if (offset < csv.Length && csv[offset] == '"') return ReadQuotedField(csv, ref offset, rowNumber);

        int start = offset;
        while (offset < csv.Length && csv[offset] is not (',' or '\r' or '\n'))
        {
            if (csv[offset] == '"') throw new InvalidDataException($"Objective CSV row {rowNumber} has an unexpected quote.");
            offset++;
        }
        return csv[start..offset];
    }

    private static string ReadQuotedField(string csv, ref int offset, int rowNumber)
    {
        offset++;
        var field = new StringBuilder();
        while (offset < csv.Length)
        {
            char current = csv[offset++];
            if (current == '"')
            {
                if (offset == csv.Length || csv[offset] != '"') return field.ToString();
                offset++;
            }
            field.Append(current);
        }
        throw new InvalidDataException($"Objective CSV row {rowNumber} has an unterminated quoted field.");
    }
}
