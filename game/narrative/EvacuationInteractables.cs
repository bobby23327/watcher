using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Investigation;
using Kind = PatrolInteractionKind;

internal sealed class EvacuationInteractables : IDisposable
{
    private const string SignalLockerScene = "res://world/quarters/models/SignalLocker.glb";
    private const float TowerInteractReach = 2.5f;
    private const float TowerFacingCosine = 0.36f;
    private const float CoreInteractReach = 2.9f;
    private const float CoreFacingCosine = 0.30f;
    private const float CorePulseRangeSquared = 95f * 95f;
    private const float SpitRaycastStartHeight = 14f;
    private const float SpitRaycastEndHeight = -4f;
    private static readonly Vector3 SpitLocalAnchor = new(-1.6f, 2.4f, -21.8f);
    private static readonly Color GuideAmber = new(1.0f, 0.72f, 0.30f);
    private static readonly Color FaultRed = new(1.0f, 0.14f, 0.08f);
    private static readonly Color CoreCyan = new(0.32f, 0.88f, 1.0f);

    internal readonly record struct CoreSite(string FactId, string SourceId, string Tag, Node3D Root, OmniLight3D Beacon);

    private readonly WatchStation _station;
    private readonly VoyageStreaming _sectors;
    private readonly InvestigationJournal _journal;
    private readonly Dictionary<string, CoreSite> _cores = new(StringComparer.Ordinal);
    private readonly Dictionary<FacilityBench, Action<FacilityBench.Equipment>> _dieselHandlers = [];
    private ScopedSceneNodes _watchBenches;
    private ScopedSceneNodes _streamedRoots;
    private PackedScene _lockerScene;
    private HandControl _lanternLever;
    private Node3D _emergencyCutoff;
    private Node3D _telegraph;
    private OmniLight3D _leverGuideLight;
    private OmniLight3D _breakerFaultLight;
    private OmniLight3D _telegraphFaultLight;
    private Label3D _telegraphReadout;
    private bool _disposed;
    private float _pulseSeconds;

    internal event Action DieselOperated;
    internal HandControl LanternLever => IsLive(_lanternLever) ? _lanternLever : null;
    internal Node3D EmergencyCutoff => IsLive(_emergencyCutoff) ? _emergencyCutoff : null;
    internal Node3D Telegraph => IsLive(_telegraph) ? _telegraph : null;
    internal int MountedCoreCount => _cores.Count;

    internal EvacuationInteractables(WatchStation station, VoyageStreaming sectors, InvestigationJournal journal)
    {
        _station = station ?? throw new ArgumentNullException(nameof(station));
        _sectors = sectors ?? throw new ArgumentNullException(nameof(sectors));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _watchBenches = new(station, node => node is FacilityBench { Test: FacilityBench.Equipment.Diesel },
            RegisterDiesel, UnregisterDiesel);
        _streamedRoots = new(sectors, IsRelayIslandRoot, RegisterIslandRoot, UnregisterIslandRoot);
        _station.RegionActorAdded += OnStationRegionAdded;
        ResolveTowerFixtures();
    }

    internal void Flush()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _watchBenches.Flush();
        _streamedRoots.Flush();
        if (!IsLive(_lanternLever) || !IsLive(_emergencyCutoff) || !IsLive(_telegraph))
            ResolveTowerFixtures();
    }

    internal void StepVisuals(float delta, Vector3 viewerWorld, EvacuationPhase phase)
    {
        if (_disposed) return;
        _pulseSeconds = (_pulseSeconds + delta) % Mathf.Tau;
        float pulse = 0.55f + 0.45f * Mathf.Sin(_pulseSeconds * 4.5f);
        UpdateTowerLights(phase, pulse);
        UpdateCoreBeacons(viewerWorld, phase, pulse);
    }

    internal void SetLeverEngaged(bool engaged)
    {
        if (LanternLever is { } lever) lever.SetDemand(engaged ? 1f : 0f);
    }

    internal void SetTelegraphProgress(bool active, float fraction)
    {
        if (!IsLive(_telegraphReadout)) return;
        if (!active)
        {
            _telegraphReadout.Hide();
            return;
        }
        int percent = Mathf.Clamp(Mathf.RoundToInt(fraction * 100f), 0, 100);
        bool chinese = TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
        string key = ControlPrompt.For(ControlCatalog.Interact, BindingDevice.KeyboardMouse) ?? "F";
        _telegraphReadout.Text = percent <= 0
            ? (chinese ? $"按住 {key} 发报 (8秒)" : $"HOLD {key} TO TRANSMIT (8s)")
            : (chinese ? $"正在发报 {percent}%" : $"TRANSMITTING {percent}%");
        _telegraphReadout.Show();
    }

    internal void RemoveCore(string factId)
    {
        if (!_cores.Remove(factId, out var site)) return;
        if (GodotObject.IsInstanceValid(site.Root)) site.Root.QueueFree();
    }

    internal bool TryGetCoreNode(string factId, out Node3D node)
    {
        if (_cores.TryGetValue(factId, out var site) && IsLive(site.Root))
        {
            node = site.Root;
            return true;
        }
        node = null;
        return false;
    }

    internal bool CanReachTelegraph(Camera3D eye) =>
        Telegraph is { } telegraph && eye.GlobalPosition.DistanceSquaredTo(telegraph.GlobalPosition) <= TowerInteractReach * TowerInteractReach;

    internal void CollectChoices(List<PatrolInteractionChoice> choices, Camera3D eye, EvacuationPhase phase)
    {
        if (_disposed || !GodotObject.IsInstanceValid(eye)) return;
        switch (phase)
        {
            case EvacuationPhase.WakeLanternLever:
                OfferTower(choices, Kind.PullLanternLever, LanternLever, eye, "evac.lantern_lever");
                break;
            case EvacuationPhase.RetrieveCores:
                OfferCores(choices, eye);
                break;
            case EvacuationPhase.BlackoutBypass:
                OfferTower(choices, Kind.ToggleEmergencyBreaker, EmergencyCutoff, eye, "evac.emergency_cutoff");
                break;
            case EvacuationPhase.OverloadBroadcast:
                OfferTower(choices, Kind.HoldEvacTelegraph, Telegraph, eye, "evac.telegraph");
                break;
        }
    }

    private static void OfferTower(List<PatrolInteractionChoice> choices, Kind kind, Node3D target, Camera3D eye, string id)
    {
        if (!IsLive(target)) return;
        var point = target.GlobalPosition + Vector3.Up * 0.25f;
        var choice = PatrolInteractionChoice.Aim(kind, target, point, eye, id);
        if (choice.DistanceSquared <= TowerInteractReach * TowerInteractReach && choice.Facing >= TowerFacingCosine)
            PatrolInteraction.OfferCandidate(choices, choice);
    }

    private void OfferCores(List<PatrolInteractionChoice> choices, Camera3D eye)
    {
        foreach (var (factId, site) in _cores)
        {
            if (_journal.Contains(factId) || !IsLive(site.Root)) continue;
            var point = site.Root.GlobalPosition + Vector3.Up * 0.35f;
            var choice = PatrolInteractionChoice.Aim(Kind.CollectRelayCore, site.Root, point, eye, factId);
            if (choice.DistanceSquared <= CoreInteractReach * CoreInteractReach && choice.Facing >= CoreFacingCosine)
                PatrolInteraction.OfferCandidate(choices, choice);
        }
    }

    private void OnStationRegionAdded(Node3D _) => ResolveTowerFixtures();

    private void ResolveTowerFixtures()
    {
        if (!IsLive(_lanternLever))
        {
            _lanternLever = FindStationFixture<HandControl>("lantern_clutch_lever");
            if (IsLive(_lanternLever)) _leverGuideLight = EnsureIndicatorLight(_lanternLever, "EvacLeverGuide", Vector3.Up * 0.16f, GuideAmber, 2.2f);
        }
        if (!IsLive(_emergencyCutoff))
        {
            _emergencyCutoff = FindStationFixture<Node3D>("emergency_cutoff");
            if (IsLive(_emergencyCutoff)) _breakerFaultLight = EnsureIndicatorLight(_emergencyCutoff, "EvacBreakerFault", new(0f, 0.56f, 0.26f), FaultRed, 2.8f);
        }
        if (!IsLive(_telegraph))
        {
            _telegraph = FindStationFixture<Node3D>("telegraph");
            if (IsLive(_telegraph))
            {
                _telegraphFaultLight = EnsureIndicatorLight(_telegraph, "EvacTelegraphFault", Vector3.Up * 0.22f, FaultRed, 2.4f);
                _telegraphReadout = EnsureTelegraphLabel(_telegraph);
            }
        }
    }

    private T FindStationFixture<T>(string fixtureId) where T : Node3D
    {
        var summit = _station.GetNodeOrNull<Node>(WindowStationRegions.SummitPath);
        if (summit == null) return null;
        return FindFixtureRecursive<T>(summit, fixtureId);
    }

    private static T FindFixtureRecursive<T>(Node root, string fixtureId) where T : Node3D
    {
        if (root is T match && root.HasMeta(WatchStation.FixtureKey) &&
            string.Equals(root.GetMeta(WatchStation.FixtureKey).ToString(), fixtureId, StringComparison.Ordinal))
            return match;
        for (int i = 0; i < root.GetChildCount(); i++)
        {
            var found = FindFixtureRecursive<T>(root.GetChild(i), fixtureId);
            if (found != null) return found;
        }
        return null;
    }

    private void RegisterDiesel(Node node)
    {
        var bench = (FacilityBench)node;
        if (_dieselHandlers.ContainsKey(bench) || !ScopedSceneNodes.Contains(_station, bench)) return;
        Action<FacilityBench.Equipment> handler = equipment =>
        {
            if (equipment == FacilityBench.Equipment.Diesel) DieselOperated?.Invoke();
        };
        bench.Operated += handler;
        _dieselHandlers.Add(bench, handler);
    }

    private void UnregisterDiesel(Node node)
    {
        if (node is not FacilityBench bench || !_dieselHandlers.Remove(bench, out var handler)) return;
        bench.Operated -= handler;
    }

    private static bool IsRelayIslandRoot(Node node) =>
        node is Node3D && (
            (node.Name == "LookoutCentre" && node.GetParent()?.Name == "Satellite") ||
            (node.Name == "SurveyBench" && node.GetParent()?.Name == "KittiwakeSignalLookout") ||
            (node.Name == "TerrainCollision" && node.GetParent()?.Name == "SpitShoalCoast"));

    private void RegisterIslandRoot(Node node)
    {
        if (node.Name == "LookoutCentre")
            MountCore(EvacuationDirector.FactCoreLegacy, "legacy.relay-core", "LEGACY",
                (Node3D)node, Vector3.Zero, 0.68f);
        else if (node.Name == "SurveyBench")
            MountCore(EvacuationDirector.FactCoreKittiwake, "kittiwake.relay-core", "KITTIWAKE",
                (Node3D)node, new(0f, 0.09f, 0f), 0.56f);
        else if (node.Name == "TerrainCollision" && node.GetParent() is Node3D spitRoot)
            MountSpitCore(spitRoot);
    }

    private void UnregisterIslandRoot(Node node)
    {
        string factId = node.Name.ToString() switch
        {
            "LookoutCentre" => EvacuationDirector.FactCoreLegacy,
            "SurveyBench" => EvacuationDirector.FactCoreKittiwake,
            "TerrainCollision" => EvacuationDirector.FactCoreSpit,
            _ => null,
        };
        if (factId != null) RemoveCore(factId);
    }

    private void MountSpitCore(Node3D spitRoot)
    {
        Vector3 localPos = ResolveSpitGround(spitRoot, SpitLocalAnchor);
        MountCore(EvacuationDirector.FactCoreSpit, "spit.relay-core", "SPIT", spitRoot, localPos, 0.72f);
    }

    private static Vector3 ResolveSpitGround(Node3D spitRoot, Vector3 fallback)
    {
        var world = spitRoot.GetWorld3D();
        if (world == null || !spitRoot.IsInsideTree()) return fallback;
        var from = spitRoot.ToGlobal(new(fallback.X, SpitRaycastStartHeight, fallback.Z));
        var to = spitRoot.ToGlobal(new(fallback.X, SpitRaycastEndHeight, fallback.Z));
        var query = PhysicsRayQueryParameters3D.Create(from, to);
        var hit = world.DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0) return fallback;
        var localHit = spitRoot.ToLocal(hit["position"].AsVector3());
        return localHit.Y >= 1.5f ? localHit : fallback;
    }

    private void MountCore(string factId, string sourceId, string tag, Node3D anchor, Vector3 localOffset, float scale)
    {
        if (_journal.Contains(factId) || _cores.ContainsKey(factId) || !IsLive(anchor)) return;
        _lockerScene ??= GD.Load<PackedScene>(SignalLockerScene)
            ?? throw new InvalidOperationException($"Missing relay core model '{SignalLockerScene}'.");
        var root = new Node3D { Name = $"EvacRelayCore_{tag}", Position = localOffset };
        var model = _lockerScene.Instantiate<Node3D>();
        model.Scale = Vector3.One * scale;
        DisableShadows(model);
        root.AddChild(model);
        var beacon = new OmniLight3D
        {
            Name = "CoreBeacon", Position = Vector3.Up * (0.58f * scale), LightColor = CoreCyan,
            LightEnergy = 1.4f, OmniRange = 4.6f, ShadowEnabled = false, OmniAttenuation = 1.25f,
        };
        root.AddChild(beacon);
        root.AddChild(new Label3D
        {
            Name = "Tag", Position = Vector3.Up * (0.95f * scale), Text = $"{tag} · RELAY CORE",
            FontSize = 28, PixelSize = 0.0042f, OutlineSize = 5, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(0.82f, 0.96f, 1.0f), VisibilityRangeEnd = 22f,
        });
        anchor.AddChild(root);
        _cores.Add(factId, new(factId, sourceId, tag, root, beacon));
    }

    private static void DisableShadows(Node root)
    {
        if (root is GeometryInstance3D geometry) geometry.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        for (int i = 0; i < root.GetChildCount(); i++) DisableShadows(root.GetChild(i));
    }

    private static OmniLight3D EnsureIndicatorLight(Node3D parent, string name, Vector3 offset, Color color, float range)
    {
        if (parent.GetNodeOrNull<OmniLight3D>(name) is { } existing) return existing;
        var light = new OmniLight3D
        {
            Name = name, Position = offset, LightColor = color, LightEnergy = 0f,
            OmniRange = range, ShadowEnabled = false, OmniAttenuation = 1.3f, Visible = false,
        };
        parent.AddChild(light);
        return light;
    }

    private static Label3D EnsureTelegraphLabel(Node3D telegraph)
    {
        const string name = "EvacTelegraphReadout";
        if (telegraph.GetNodeOrNull<Label3D>(name) is { } existing) return existing;
        var label = new Label3D
        {
            Name = name, Position = Vector3.Up * 0.28f, FontSize = 30, PixelSize = 0.0036f, OutlineSize = 5,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(0.98f, 0.86f, 0.64f),
            VisibilityRangeEnd = 5f, Visible = false,
        };
        telegraph.AddChild(label);
        return label;
    }

    private void UpdateTowerLights(EvacuationPhase phase, float pulse)
    {
        SetLight(_leverGuideLight, phase == EvacuationPhase.WakeLanternLever, 0.42f * pulse);
        SetLight(_breakerFaultLight, phase == EvacuationPhase.BlackoutBypass, 0.85f * pulse);
        SetLight(_telegraphFaultLight, phase == EvacuationPhase.OverloadBroadcast, 0.78f * pulse);
        if (phase != EvacuationPhase.OverloadBroadcast && IsLive(_telegraphReadout)) _telegraphReadout.Hide();
    }

    private void UpdateCoreBeacons(Vector3 viewerWorld, EvacuationPhase phase, float pulse)
    {
        bool active = phase == EvacuationPhase.RetrieveCores;
        foreach (var site in _cores.Values)
        {
            if (!IsLive(site.Beacon)) continue;
            bool visible = active && site.Root.GlobalPosition.DistanceSquaredTo(viewerWorld) <= CorePulseRangeSquared;
            site.Beacon.Visible = visible;
            if (visible) site.Beacon.LightEnergy = 1.55f * pulse;
        }
    }

    private static void SetLight(OmniLight3D light, bool visible, float energy)
    {
        if (!IsLive(light)) return;
        light.Visible = visible;
        if (visible) light.LightEnergy = energy;
    }

    private static bool IsLive(Node3D node) => GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _station.RegionActorAdded -= OnStationRegionAdded;
        foreach (var (bench, handler) in _dieselHandlers)
            if (GodotObject.IsInstanceValid(bench)) bench.Operated -= handler;
        _dieselHandlers.Clear();
        foreach (var site in _cores.Values)
            if (GodotObject.IsInstanceValid(site.Root)) site.Root.QueueFree();
        _cores.Clear();
        FreeNode(_leverGuideLight);
        FreeNode(_breakerFaultLight);
        FreeNode(_telegraphFaultLight);
        FreeNode(_telegraphReadout);
        _watchBenches?.Dispose();
        _streamedRoots?.Dispose();
        _watchBenches = null;
        _streamedRoots = null;
        DieselOperated = null;
    }

    private static void FreeNode(Node node)
    {
        if (GodotObject.IsInstanceValid(node)) node.QueueFree();
    }
}
