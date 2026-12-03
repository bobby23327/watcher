using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class LegacyBridgeAssemblyTest : AsyncSceneTest
{
    private const string Coast = "res://world/voyage/legacy_watch/coast.tscn";
    private const string Bridge = "LegacyWatchCoast/BasaltIsland/RopeBridge";
    private const string FirstBay = "SuspensionAssembly/DeckBay00";
    private const int MaximumInstallSteps = 600;
    private readonly Node3D _streamer = new();
    private readonly VoyageSceneSlot _slot = new(Coast, new(-1120, 860), VoyageSceneSlot.Layer.Near);

    protected override async Task RunTest()
    {
        Root.AddChild(_streamer);
        var packed = GD.Load<PackedScene>(Coast) ?? throw new InvalidOperationException($"Cannot load {Coast}.");
        _slot.Reuse(packed);
        var cold = await Install("cold");
        var deck = cold.BakedDeck;
        ReuseCoast("cold");
        Require(!GodotObject.IsInstanceValid(cold), "The first coast remained after release.");
        var warm = await Install("warm");
        Require(warm.BakedDeck == deck, "The warm return did not reuse the baked deck.");
        ReuseCoast("warm");
        await CancelMidAssembly();
        _streamer.Free();
        Quit();
    }

    private void ReuseCoast(string label)
    {
        long started = Stopwatch.GetTimestamp();
        var packed = _slot.Release();
        GD.Print($"Legacy coast {label} release: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2} ms.");
        _slot.Reuse(packed);
    }

    private async Task<CoastalRopeBridge> Install(string label)
    {
        Vector2 origin = new(-1024, 1024);
        long started = Stopwatch.GetTimestamp();
        _slot.Stage(origin);
        double stage = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        int steps = 0, bridgeSteps = 0;
        double bridgePeak = 0;
        bool preparing = false;
        while (_slot.CanInstall)
        {
            Require(++steps <= MaximumInstallSteps, "The legacy coast never completed installation.");
            double elapsed = MountStep();
            var bridge = _streamer.GetNodeOrNull<CoastalRopeBridge>(Bridge);
            bool pending = bridge != null && !bridge.IsPhysicsProcessing();
            if (preparing || pending)
            {
                bridgeSteps++;
                bridgePeak = Math.Max(bridgePeak, elapsed);
            }
            if (pending) CheckPending(bridge);
            preparing = pending;
            if (_slot.CanInstall) await ToSignal(this, SignalName.ProcessFrame);
        }
        Require(bridgeSteps > 1, "The bridge installation was not split.");
        GD.Print($"Legacy bridge {label}: stage {stage:F2} ms, {bridgeSteps} mount steps, peak {bridgePeak:F2} ms.");
        return await VerifyReady(origin);
    }

    private async Task<CoastalRopeBridge> VerifyReady(Vector2 origin)
    {
        Require(_slot.State == VoyageSceneSlot.Phase.Installed && !_slot.CollisionAvailable,
            "The completed coast must wait for a physics step.");
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        _slot.ApplyVisibility();
        var bridge = _streamer.GetNode<CoastalRopeBridge>(Bridge);
        Require(_slot.Available && _slot.Presented && bridge.IsPhysicsProcessing(), "The bridge or coast is still gated.");
        Require(bridge.GetNode<RopeStrain>("RopeStrain").ProcessMode == Node.ProcessModeEnum.Inherit,
            "The installed bridge must restore its audio processing mode.");
        var landing = bridge.MainAnchor + new Vector3(-1120 - origin.X, 0, 860 - origin.Y);
        Require(bridge.SampleDeckPosition(0f).IsEqualApprox(landing), "The bridge pose lost the voyage origin.");
        var center = bridge.SampleDeckPosition(0.5f);
        using var ray = PhysicsRayQueryParameters3D.Create(center + Vector3.Up * 2f, center - Vector3.Up * 0.25f);
        using var hit = Root.World3D.DirectSpaceState.IntersectRay(ray);
        Require(hit.Count > 0 && hit["collider"].AsGodotObject() is BridgeDeckBay,
            "The installed bridge did not provide live tread collision.");
        return bridge;
    }

    private async Task CancelMidAssembly()
    {
        _slot.Stage(Vector2.Zero);
        for (int step = 0; step < MaximumInstallSteps && _slot.CanInstall; step++)
        {
            MountStep();
            var bridge = _streamer.GetNodeOrNull<CoastalRopeBridge>(Bridge);
            var bay = bridge?.GetNodeOrNull<BridgeDeckBay>(FirstBay);
            if (bay != null)
            {
                CheckPending(bridge);
                _slot.Rebase(new(-1024, 1024));
                _slot.Release();
                Require(!GodotObject.IsInstanceValid(bridge) && !GodotObject.IsInstanceValid(bay),
                    "Cancelling a partly installed coast retained the bridge or its tread.");
                return;
            }
            await ToSignal(this, SignalName.ProcessFrame);
        }
        throw new InvalidOperationException("The bridge could not be cancelled during installation.");
    }

    private double MountStep()
    {
        long started = Stopwatch.GetTimestamp();
        _slot.InstallStep(_streamer);
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private void CheckPending(CoastalRopeBridge bridge)
    {
        Require(!_slot.CollisionAvailable && !bridge.IsVisibleInTree() && !bridge.IsPhysicsProcessing(),
            "An unfinished bridge escaped the coast gate.");
        Require(bridge.GetNode<RopeStrain>("RopeStrain").ProcessMode == Node.ProcessModeEnum.Disabled,
            "Bridge audio started before the deck pose was available.");
    }

    private static void Require(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
