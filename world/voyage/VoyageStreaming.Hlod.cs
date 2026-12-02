using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class VoyageStreaming
{
    private const float PrefetchReleasePixels = 0.75f;
    private readonly List<CoastSlots> _hlodCoasts = new();
    private CoastSlots _homeHlod;
    private IslandHlodView? _lastHlodView;
    private float _lastMagnification = 1f;

    internal bool HomeIsDetailed => _homeHlod?.ShowsProxy != true;
    internal bool HasHlod => _hlodCoasts.Count != 0;

    internal IslandHlodStatus GetHlodStatus(string coastId) => RequireHlodCoast(coastId).HlodStatus;

    internal void SetHlodProbeVisibility(string coastId, bool visible) =>
        RequireHlodCoast(coastId).SetProbeVisibility(visible);

    internal void PresentHlod(Camera3D camera, Vector2 player, float magnification, float seconds, bool holdHomeNear = false)
    {
        if (!HasHlod || !IslandHlodView.TryCapture(camera, out var view)) return;
        ValidatePoint(player);
        if (!float.IsFinite(magnification) || magnification < 1f)
            throw new ArgumentOutOfRangeException(nameof(magnification));
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        _lastHlodView = view;
        _lastMagnification = magnification;
        var frustum = camera.GetFrustum();
        foreach (var coast in _hlodCoasts)
        {
            var bounds = HlodWorldBounds(coast);
            float distance = VoyageChartIndex.Distance(coast.Coast, player);
            bool nearRequired = distance <= InstallDistance ||
                (coast.IsHome ? holdHomeNear : coast.IsReady && distance <= ReleaseDistance);
            coast.PresentHlod(view, bounds, IslandHlodView.IsInView(bounds, frustum), nearRequired, seconds);
        }
    }

    private CoastSlots RequireHlodCoast(string coastId) =>
        _hlodCoasts.SingleOrDefault(coast => coast.Coast.Id == coastId)
        ?? throw new ArgumentException($"No HLOD coast '{coastId}'.", nameof(coastId));

    private Aabb HlodWorldBounds(CoastSlots coast)
    {
        var center = coast.Coast.Center - _origin;
        var bounds = coast.Coast.VisualLod.VisualBounds;
        return new(bounds.Position + new Vector3(center.X, 0f, center.Y), bounds.Size);
    }

    private void ShiftCachedHlodView(Vector2 shift)
    {
        if (_lastHlodView is { } view)
            _lastHlodView = view with { Eye = view.Eye + new Vector3(shift.X, 0f, shift.Y) };
    }

    private void RegisterHlod(CoastSlots coast)
    {
        if (coast.Hlod == null) return;
        _hlodCoasts.Add(coast);
        if (coast.IsHome) _homeHlod = coast;
    }

    private void RefreshMiddleProxies(Vector2 player, Vector2 forecast)
    {
        if (_lastHlodView is not { } view) return;
        var offset = forecast - player;
        var advance = new Vector3(offset.X, 0f, offset.Y);
        foreach (var coast in _hlodCoasts)
        {
            var middle = coast.Middle;
            float minimum = middle.WantsRead ? PrefetchReleasePixels : IslandHlodState.DemotePixels;
            float forecastError = view.ForecastErrorPixels(HlodWorldBounds(coast), advance, _lastMagnification,
                coast.Coast.VisualLod.FarErrorMeters);
            bool prepare = coast.Proxy.WantsEntry && (coast.NeedsMiddle || forecastError >= minimum);
            float distance = VoyageChartIndex.Distance(coast.Coast, player);
            SetDemand(middle, prepare, prepare, distance);
        }
    }

    private bool HoldNearForHlod(VoyageSceneSlot slot)
    {
        if (_lastHlodView == null || slot.Detail != VoyageSceneSlot.Layer.Near) return false;
        foreach (var coast in _hlodCoasts)
            if (coast.HoldsNearForProxy(slot)) return true;
        return false;
    }

    private void UpdateFallbackVisibility(CoastSlots coast)
    {
        if (coast.Hlod == null || _lastHlodView == null) coast.UpdateProxy();
    }

    private sealed partial class CoastSlots
    {
        private bool _probeVisible = true;
        internal VoyageCoastDefinition Coast { get; }
        internal bool IsHome { get; }
        internal VoyageSceneSlot Middle { get; private set; }
        internal IslandHlodState Hlod { get; private set; }
        internal bool ShowsProxy => Hlod?.Displayed is IslandVisualTier.Far or IslandVisualTier.Mid;
        internal bool NeedsMiddle => Hlod.Desired == IslandVisualTier.Mid ||
            Hlod.Displayed == IslandVisualTier.Mid || Hlod.IsTransitioning;
        internal IslandHlodStatus HlodStatus => Hlod.Status(AvailableTiers());

        private void ConfigureHlod()
        {
            if (Coast.VisualLod is not { } profile) return;
            Hlod = new();
            Middle = new(profile.MiddleScene, Coast.Center, VoyageSceneSlot.Layer.Proxy, IslandVisualTier.Mid) { Show = false };
        }

        internal bool HoldsNearForProxy(VoyageSceneSlot slot) => Proxy.WantsEntry && !Proxy.Available &&
            Hlod.Displayed == IslandVisualTier.Near && (slot == Terrain || slot == Facilities);

        internal void PresentHlod(IslandHlodView view, Aabb bounds, bool inView, bool nearRequired, float seconds)
        {
            var available = AvailableTiers();
            var profile = Coast.VisualLod;
            float farError = inView ? view.ErrorPixels(bounds, profile.FarErrorMeters) : 0f;
            float middleError = inView ? view.ErrorPixels(bounds, profile.MiddleErrorMeters) : 0f;
            Hlod.Select(farError, middleError, nearRequired, available.Near);
            Hlod.Step(available, seconds);
            ApplyHlodVisibility();
        }

        internal void SetProbeVisibility(bool visible)
        {
            _probeVisible = visible;
            ApplyHlodVisibility();
        }

        private IslandHlodAvailability AvailableTiers()
        {
            bool far = Proxy.Available;
            return new(IsHome || IsReady, Middle.Available && far, far);
        }

        private void ApplyHlodVisibility()
        {
            bool blend = Hlod.IsTransitioning;
            bool near = Hlod.Displayed == IslandVisualTier.Near;
            bool far = Hlod.Displayed == IslandVisualTier.Far;
            bool middle = Hlod.Displayed == IslandVisualTier.Mid;
            SetNearVisibility(IsHome || near);
            SetFarVisible(blend || far || middle);
            Middle.Show = blend || middle;
            Middle.ApplyVisibility();
            Proxy.HlodProxy?.Present(_probeVisible && !blend && far, _probeVisible && blend,
                _probeVisible && (blend || far || middle), Hlod.MidCoverage);
            Middle.HlodProxy?.Present(_probeVisible && !blend && middle, _probeVisible && blend, false, Hlod.MidCoverage);
        }
    }
}
