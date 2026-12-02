using Godot;
using System;
using System.Collections.Generic;

internal sealed class WatchIslandVisuals : IDisposable
{
    private static readonly string[] ShoreRoots =
    [
        "BasaltIsland", "Harbour", "OffshoreFlotsam", "CoastalDetails", "Runoff", "SurfaceRain/Splashes",
    ];

    private static readonly string[] RegionRoots =
        [WindowStationRegions.SummitPath, WindowStationRegions.InstrumentsPath, "StormFixtures"];

    [Flags]
    private enum HideReason { None = 0, Remote = 1, OffshoreOpening = 2 }

    private sealed class Visibility(Node3D root)
    {
        private HideReason _reasons;
        private bool _visibleBeforeHold;

        internal bool WaveBarrierVisible => _reasons == HideReason.Remote ? _visibleBeforeHold : root.Visible;

        internal void SetHidden(HideReason reason, bool hidden)
        {
            var reasons = hidden ? _reasons | reason : _reasons & ~reason;
            if (reasons == _reasons || !GodotObject.IsInstanceValid(root)) return;
            if (_reasons == HideReason.None) _visibleBeforeHold = root.Visible;
            _reasons = reasons;
            root.Visible = reasons == HideReason.None && _visibleBeforeHold;
        }
    }

    private readonly WatchStation _station;
    private readonly Func<MeshInstance3D, bool> _waveBarrierVisibility;
    private readonly Dictionary<Node3D, Visibility> _detailRoots = [];
    private readonly Dictionary<Node3D, Visibility> _openingRoots = [];
    private bool _detailed = true;
    private bool _disposed;

    internal WatchIslandVisuals(WatchStation station)
    {
        _station = station ?? throw new ArgumentNullException(nameof(station));
        if (!station.IsNodeReady()) throw new InvalidOperationException("Assemble WATCH before binding its voyage visuals.");
        _waveBarrierVisibility = WaveBarrierVisible;
        foreach (var path in ShoreRoots)
        {
            if (station.GetNodeOrNull(path) is not Node3D root)
                throw new InvalidOperationException($"Missing WATCH detail root {path}.");
            Track(root);
        }
        foreach (var path in RegionRoots)
            if (station.GetNodeOrNull(path) is Node3D region) Track(region);
        station.RegionActorAdded += TrackRegion;
    }

    private void TrackRegion(Node3D region)
    {
        if (region is WindowTowerSite or Instruments or StormFixtures) Track(region);
    }

    private void Track(Node3D root)
    {
        var visibility = new Visibility(root);
        _detailRoots.Add(root, visibility);
        visibility.SetHidden(HideReason.Remote, !_detailed);
    }

    internal void HoldForOffshoreOpening(Node3D root)
    {
        var visibility = _detailRoots.GetValueOrDefault(root) ?? new Visibility(root);
        _openingRoots.Add(root, visibility);
        visibility.SetHidden(HideReason.OffshoreOpening, true);
    }

    internal void ReleaseFromOffshoreOpening(Node3D root)
    {
        if (_openingRoots.Remove(root, out var visibility))
            visibility.SetHidden(HideReason.OffshoreOpening, false);
    }

    internal void SetDetailed(bool detailed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_detailed == detailed) return;
        // On returning to WATCH the detailed coast takes over as a whole, even during startup.
        if (detailed) ReleaseOpeningRoots();
        SetRemoteRoots(!detailed);
        PresentStation(detailed);
        _detailed = detailed;
    }

    private void SetRemoteRoots(bool remote)
    {
        foreach (var visibility in _detailRoots.Values)
            visibility.SetHidden(HideReason.Remote, remote);
    }

    private void PresentStation(bool detailed)
    {
        _station.PresentVoyageBeacon(detailed);
        _station.VoyageWaveBarrierVisibility = detailed ? null : _waveBarrierVisibility;
    }

    private bool WaveBarrierVisible(MeshInstance3D mesh)
    {
        // Waterline geometry remains available while the WATCH proxy owns the rendered coast.
        for (Node3D root = mesh; root != null; root = root.GetParentNode3D())
        {
            bool visible = _detailRoots.TryGetValue(root, out var detail) ? detail.WaveBarrierVisible : root.Visible;
            if (!visible) return false;
        }
        return true;
    }

    private void ReleaseOpeningRoots()
    {
        foreach (var visibility in _openingRoots.Values)
            visibility.SetHidden(HideReason.OffshoreOpening, false);
        _openingRoots.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _station.RegionActorAdded -= TrackRegion;
        ReleaseOpeningRoots();
        if (!_detailed)
        {
            SetRemoteRoots(false);
            if (GodotObject.IsInstanceValid(_station)) PresentStation(detailed: true);
        }
        _detailRoots.Clear();
        _disposed = true;
    }
}
