using System;

namespace Watcher.Domain.Stations;

public sealed record FixtureId
{
    public string Value { get; }

    public FixtureId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }
}
