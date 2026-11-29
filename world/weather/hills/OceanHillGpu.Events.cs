using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class OceanHillGpu
{
    private const int EventSlots = OceanHillSystem.MaximumLocalEvents;
    private readonly Vector4[] _eventParameters = new Vector4[Layers * EventSlots * 3];
    private readonly Vector4[] _eventWarp = new Vector4[Layers];
    private readonly int[] _eventCounts = new int[Layers];
    private readonly Dictionary<ulong, ulong> _boundEventVersions = new();
    private ulong _eventVersion;

    private void UpdateEvents(int slot, OceanHillSnapshot snapshot)
    {
        if (snapshot.LocalEventCount == 0 && _eventCounts[slot] == 0) return;
        _eventCounts[slot] = snapshot.LocalEventCount;
        _eventWarp[slot] = snapshot.Field;
        for (int i = 0; i < EventSlots; i++)
        {
            int index = 3 * (EventSlots * slot + i);
            var entity = i < snapshot.LocalEventCount ? snapshot.LocalEvents[i] : default;
            _eventParameters[index] = entity.Data0;
            _eventParameters[index + 1] = entity.Data1;
            _eventParameters[index + 2] = entity.Data2;
        }
        _eventVersion++;
    }

    internal void BindEvents(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        ulong id = material.GetInstanceId();
        if (_boundEventVersions.TryGetValue(id, out var last) && last == _eventVersion) return;
        _boundEventVersions[id] = _eventVersion;
        int count = Math.Max(_eventCounts[0], _eventCounts[1]);
        material.SetShaderParameter("ocean_hill_event_count", count);
        if (count == 0) return;
        material.SetShaderParameter("ocean_hill_events", _eventParameters);
        material.SetShaderParameter("ocean_hill_event_warp", _eventWarp);
    }
}
