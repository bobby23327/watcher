using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class VoyageStreaming
{
    private const float PrefetchReleasePixels = 0.75f;
    private const float MiddlePrefetchHysteresisMeters = 32f;
    private readonly List<CoastSlots> _hlodCoasts = new();
    private CoastSlots _homeHlod;
    private IslandHlodView? _lastHlodView;
    private (IslandHlodView.CameraFrame View, Vector2 Origin)? _projectedHlodFrame;
    private float _lastMagnification = 1f;
    // HLOD runs after physics, so a deferred reveal must get a turn before more mounting.
    private bool _needsHlodPublication;

    internal bool HomeIsDetailed => _homeHlod?.ShowsProxy != true;
    internal bool HasHlod => _hlodCoasts.Count != 0;

    internal IslandHlodStatus GetHlodStatus(string coastId) => RequireHlodCoast(coastId).HlodStatus;

    internal void SetHlodProbeVisibility(string coastId, bool visible) =>
        RequireHlodCoast(coastId).SetProbeVisibility(visible);

    internal void PresentHlod(Camera3D camera, Vector2 player, float magnification, float seconds, bool holdHomeNear = false)
    {
        _needsHlodPublication = false;
        if (!HasHlod || !IslandHlodView.TryCapture(camera, out var view, out var frame)) return;
        ValidatePoint(player);
        if (!float.IsFinite(magnification) || magnification < 1f)
            throw new ArgumentOutOfRangeException(nameof(magnification));
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        _lastHlodView = view;
        _lastMagnification = magnification;
        RefreshProjectedErrors(camera, view, frame);
        foreach (var coast in _hlodCoasts)
        {
            float distance = VoyageChartIndex.Distance(coast.Coast, player);
            bool nearRequired = distance <= InstallDistance ||
                (_focus is Vector2 streamFocus && VoyageChartIndex.Distance(coast.Coast, streamFocus) <= InstallDistance) ||
                (coast.IsHome ? holdHomeNear : coast.IsReady && distance <= ReleaseDistance);
            if (!coast.PresentHlod(this, nearRequired, seconds))
                _needsHlodPublication = true;
        }
    }

    private void RefreshProjectedErrors(Camera3D camera, IslandHlodView view, IslandHlodView.CameraFrame frame)
    {
        if (_projectedHlodFrame == (frame, _origin)) return;
        _projectedHlodFrame = (frame, _origin);
        using var frustum = (Godot.Collections.Array)camera.GetFrustum();
        foreach (var coast in _hlodCoasts)
        {
            var bounds = HlodWorldBounds(coast);
            coast.Project(view, bounds, IslandHlodView.IsInView(bounds, frustum));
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
            float distance = VoyageChartIndex.Distance(coast.Coast, player);
            bool prepare = ShouldPrepareMiddle(coast, distance, forecast, view, advance);
            SetDemand(middle, prepare, prepare, distance);
        }
    }

    private bool ShouldPrepareMiddle(CoastSlots coast, float distance, Vector2 forecast, IslandHlodView view, Vector3 advance)
    {
        if (!coast.Proxy.WantsEntry) return false;
        if (coast.NeedsMiddle) return true;
        bool prefetched = coast.Middle.WantsRead;
        float departureBand = PrefetchDistance - (prefetched ? MiddlePrefetchHysteresisMeters : 0f);
        if (coast.HasStableNear && distance < departureBand &&
            VoyageChartIndex.Distance(coast.Coast, forecast) < departureBand) return false;
        float minimum = prefetched ? PrefetchReleasePixels : IslandHlodState.DemotePixels;
        return coast.Forecast(view, HlodWorldBounds(coast), advance, _lastMagnification) >= minimum;
    }

    private bool HoldNearForHandoff(VoyageSceneSlot slot)
    {
        if (slot.Detail != VoyageSceneSlot.Layer.Near || !slot.Presented) return false;
        foreach (var coast in _proxies)
            if (_coasts[coast].HoldsNearForProxy(slot, _lastHlodView.HasValue)) return true;
        return false;
    }

    private void UpdateFallbackVisibility(CoastSlots coast)
    {
        if (coast.Hlod == null || _lastHlodView == null) coast.UpdateProxy(this);
    }

    private sealed partial class CoastSlots
    {
        private bool _probeVisible = true;
        private (float Far, float Middle) _errors;
        private (float Far, float Middle, bool Required, bool NearReady)? _selected;
        private (IslandHlodView View, Aabb Bounds, Vector3 Advance, float Magnification)? _forecast;
        private float _forecastPixels;
        internal VoyageCoastDefinition Coast { get; }
        internal bool IsHome { get; }
        internal VoyageSceneSlot Middle { get; private set; }
        internal IslandHlodState Hlod { get; private set; }
        internal bool ShowsProxy => Hlod?.Displayed is IslandVisualTier.Far or IslandVisualTier.Mid;
        internal bool NeedsMiddle => Hlod.Desired == IslandVisualTier.Mid ||
            Hlod.Displayed == IslandVisualTier.Mid || Hlod.IsTransitioning;
        internal bool HasStableNear => ShowsNear && ReadyForLanding;
        internal IslandHlodStatus HlodStatus => Hlod.Status(AvailableTiers());

        private void ConfigureHlod()
        {
            if (Coast.VisualLod is not { } profile) return;
            Hlod = new();
            Middle = new(profile.MiddleScene, Coast.Center, VoyageSceneSlot.Layer.Proxy, IslandVisualTier.Mid) { Show = false };
        }

        internal bool HoldsNearForProxy(VoyageSceneSlot slot, bool usesHlod) => Proxy.WantsEntry &&
            (slot == Terrain || slot == Facilities) &&
            (usesHlod && Hlod != null ? Hlod.Displayed == IslandVisualTier.Near : !Proxy.Presented);

        internal void Project(IslandHlodView view, Aabb bounds, bool inView)
        {
            var profile = Coast.VisualLod;
            _errors = inView ? (view.ErrorPixels(bounds, profile.FarErrorMeters), view.ErrorPixels(bounds, profile.MiddleErrorMeters)) : default;
        }

        internal float Forecast(IslandHlodView view, Aabb bounds, Vector3 advance, float magnification)
        {
            var input = (view, bounds, advance, magnification);
            if (_forecast == input) return _forecastPixels;
            _forecast = input;
            _forecastPixels = view.ForecastErrorPixels(bounds, advance, magnification, Coast.VisualLod.FarErrorMeters);
            return _forecastPixels;
        }

        internal bool PresentHlod(VoyageStreaming owner, bool nearRequired, float seconds)
        {
            var available = AvailableTiers();
            var selection = (_errors.Far, _errors.Middle, nearRequired, available.Near);
            if (_selected != selection)
            {
                _selected = selection;
                Hlod.Select(_errors.Far, _errors.Middle, nearRequired, available.Near);
            }
            if ((Hlod.NeedsPublication(available, seconds) || NeedsNearReveal(ShowsNear)) && !owner.TryClaimFrame()) return false;
            Hlod.Step(available, seconds);
            ApplyHlodVisibility();
            return true;
        }

        internal void SetProbeVisibility(bool visible)
        {
            _probeVisible = visible;
            ApplyHlodVisibility();
        }

        private IslandHlodAvailability AvailableTiers()
        {
            bool far = Proxy.Available;
            bool near = IsHome ? (!ShowsProxy || !far || Terrain.Available) : IsReady && (Terrain.WantsEntry || !far);
            return new(near, Middle.Available && far, far);
        }

        private void ApplyHlodVisibility()
        {
            bool blend = Hlod.IsTransitioning;
            bool far = Hlod.Displayed == IslandVisualTier.Far;
            bool middle = Hlod.Displayed == IslandVisualTier.Mid;
            SetNearVisibility(ShowsNear);
            SetFarVisible(blend || far || middle);
            Middle.Show = blend || middle;
            Middle.ApplyVisibility();
            Proxy.HlodProxy?.Present(_probeVisible && !blend && far, _probeVisible && blend,
                _probeVisible && (blend || far || middle), Hlod.MidCoverage);
            Middle.HlodProxy?.Present(_probeVisible && !blend && middle, _probeVisible && blend, false, Hlod.MidCoverage);
        }

        private bool ShowsNear => Hlod.Displayed == IslandVisualTier.Near || (IsHome && !ShowsProxy);
    }
}
