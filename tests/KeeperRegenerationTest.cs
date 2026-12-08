using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperRegenerationTest : WatchStartupTest
{
    private const float Tolerance = 0.08f;

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup();
            await WaitFor(() => Player.HasControlInput, "Patrol control did not become available.");
            var overlay = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay");
            var clock = Station.Clock;
            Require(clock.SetRateMultiplier(IslandClock.StandardRate) == Error.Ok, "Cannot set 1x clock rate.");

            // Taking damage opens the temporary readout and starts the 30-second injury cooldown.
            Player.Vitals.ApplyDamage(40f);
            Require(overlay.IsReadoutVisible, "Damage did not show the temporary health readout.");
            await Ticks(3.0f);
            Require(!overlay.IsReadoutVisible, "Temporary damage readout stayed open after expiring.");
            await Ticks(26.5f);
            Require(Mathf.Abs(Player.Vitals.Health - 60f) < 0.001f,
                $"Health regenerated before the 30s delay elapsed ({Player.Vitals.Health:F2}).");
            Require(!overlay.IsReadoutVisible, "Health readout reappeared during cooldown.");

            // Paused game clock (0x) halts game-time regeneration even once cooldown has completed.
            Require(clock.SetRateMultiplier(0d) == Error.Ok, "Cannot pause the station clock.");
            await Ticks(2.0f);
            Require(Player.Vitals.SecondsUntilRegeneration == 0f, "Cooldown did not complete across 31.5 real seconds.");
            Require(Mathf.Abs(Player.Vitals.Health - 60f) < 0.001f,
                $"Health regenerated while the game clock was paused ({Player.Vitals.Health:F2}).");

            // At 1x clock (30 real seconds = 1 game hour), regeneration restores 5 HP silently without popping the HUD badge.
            Require(clock.SetRateMultiplier(IslandClock.StandardRate) == Error.Ok, "Cannot restore 1x clock rate.");
            await Ticks(30.0f);
            Require(Mathf.Abs(Player.Vitals.Health - 65f) < Tolerance,
                $"Expected ~65 HP after 1 game hour at 1x, got {Player.Vitals.Health:F2}.");
            Require(Player.Vitals.LastChangeReason == HealthChangeReason.Regeneration,
                $"Expected Regeneration reason, got {Player.Vitals.LastChangeReason}.");
            Require(!overlay.IsReadoutVisible, "Passive regeneration popped up the bottom-left health HUD badge.");

            // Taking damage resets the 30-second delay.
            Player.Vitals.ApplyDamage(10f);
            float afterSecondHit = Player.Vitals.Health;
            Require(Mathf.Abs(Player.Vitals.SecondsUntilRegeneration - KeeperVitals.RegenerationDelaySeconds) < 0.01f,
                "Fresh damage did not reset the 30s regeneration delay.");
            Require(overlay.IsReadoutVisible, "Fresh damage did not display the health readout.");
            await Ticks(5.0f);
            Require(Mathf.Abs(Player.Vitals.Health - afterSecondHit) < 0.001f && !overlay.IsReadoutVisible,
                $"Fresh damage failed to pause regeneration ({Player.Vitals.Health:F2} vs {afterSecondHit:F2}).");

            // Complete the fresh 30s delay, then accelerate the game clock (20x) to recover all remaining HP (9 game hours = 13.5 real seconds).
            await Ticks(25.0f);
            Require(Mathf.Abs(Player.Vitals.Health - afterSecondHit) < Tolerance,
                $"Health regenerated too early after reset ({Player.Vitals.Health:F2} vs {afterSecondHit:F2}).");
            Require(clock.SetRateMultiplier(IslandClock.MaxRate) == Error.Ok, "Cannot set 20x clock rate.");
            await Ticks(14.0f);
            Require(Player.Vitals.Health == KeeperVitals.FullHealth,
                $"Expected full health after >9 game hours at 20x, got {Player.Vitals.Health:F2}.");
            Require(!overlay.IsReadoutVisible && !overlay.Visible,
                "Health overlay remained visible after silently regenerating to full health.");
        }
        finally { await ClosePatrol(); }
        GD.Print("Keeper natural regeneration passed 30s delay, damage reset, game-clock scaling, and silent HUD behavior.");
        Quit();
    }

    private async Task Ticks(float seconds)
    {
        int count = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitFor(Func<bool> ready, string failure)
    {
        const ulong TimeoutMilliseconds = 15000;
        ulong start = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - start >= TimeoutMilliseconds) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }
}
