using System;
using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class HelmDynamicsTests
{
    private const float Tick = 1f / 60f;
    private const float SettleAngle = .05f;
    private const float SettleVelocity = .10f;

    [TestMethod]
    public void InvalidConfigurationAndSamplesFailAtTheBoundary()
    {
        Assert.ThrowsException<InvalidOperationException>(() => default(HelmDynamics).Step(new(Tick)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => HelmDynamics.Create(HelmSettings.Default with { PlayerStrength = 4f }));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => HelmDynamics.Create(HelmSettings.Default with { Inertia = .001f }));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => HelmDynamics.Create(HelmSettings.Default with { MaxVisualJitterDeg = float.NaN }));
        var helm = HelmDynamics.CreateDefault();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => helm.Step(new(float.NaN)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => helm.Step(new(Tick, SpeedNorm: -1f)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => helm.Step(new(Tick, HullRollVel: float.PositiveInfinity)));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => helm.Reset(-2f));
    }

    [TestMethod]
    public void FirstStepAndSampleGapsDoNotProduceSpuriousKick()
    {
        var helm = HelmDynamics.CreateDefault();
        Assert.IsTrue(helm.Step(new(Tick, 1f, SpeedNorm: 1f, SeaState: 1f, HullRollVel: 5f)));
        Assert.AreEqual(0f, helm.KickImpulse01);
        Assert.AreEqual(.25f, helm.Effort01);
        Assert.IsTrue(helm.WheelAngle > 0f);
        var uninterrupted = helm;
        Assert.IsFalse(helm.Step(new(0f, HullRollVel: -5f)));
        Assert.IsFalse(helm.Step(new(-.1f, HullRollVel: -5f)));
        helm.Step(new(.5f, SpeedNorm: 1f, SeaState: 1f, HullRollVel: 5.5f));
        uninterrupted.Step(new(.5f, SpeedNorm: 1f, SeaState: 1f, HullRollVel: 5.5f));
        Assert.AreEqual(uninterrupted.WheelAngle, helm.WheelAngle);
        Assert.AreEqual(uninterrupted.WheelVisualDeg, helm.WheelVisualDeg);
        Assert.AreEqual(.85f * 1.20f * 1.25f / 3.50f, helm.KickImpulse01, 1e-6f);
        Assert.IsTrue(helm.WheelAngle is >= -1f and <= 1f && helm.RudderAngle is >= -1f and <= 1f);
        float beforeGap = helm.WheelAngle;
        helm.ResetRollSample();
        Assert.AreEqual(beforeGap, helm.WheelAngle);
        helm.Step(new(Tick, SpeedNorm: 1f, SeaState: 1f, HullRollVel: -5f));
        Assert.AreEqual(0f, helm.KickImpulse01);
        helm.Reset(.5f);
        Assert.AreEqual(.5f, helm.RudderAngle);
        Assert.AreEqual(54f, helm.WheelVisualDeg);
        helm.Reset();
        helm.Step(new(Tick, .5f));
        Assert.AreEqual(.125f, helm.Effort01);
    }

    [TestMethod]
    public void DriftSpeedHasASeparateRetainAndReleaseThreshold()
    {
        var helm = HelmDynamics.CreateDefault();
        for (int i = 0; i < 30; i++) helm.Step(new(Tick, .7f));
        float releasedAngle = helm.WheelAngle;
        Assert.IsTrue(releasedAngle > .2f && helm.WheelVelocity > 0f);
        for (int i = 0; i < 300; i++)
        {
            float speed = i == 0 ? .28f : .33f;
            helm.Step(new(Tick, SpeedNorm: speed / 12f, SeaState: 1f, HullRollVel: MathF.Sin(i)));
            Assert.AreEqual(releasedAngle, helm.WheelAngle);
            Assert.AreEqual(0f, helm.WheelVelocity);
            Assert.AreEqual(0f, helm.KickImpulse01);
        }
        helm.ResetRollSample();
        helm.Step(new(Tick, SpeedNorm: .36f / 12f));
        Assert.IsTrue(helm.WheelAngle < releasedAngle);
        float exiting = helm.WheelAngle;
        helm.Step(new(Tick, SpeedNorm: .33f / 12f));
        Assert.IsTrue(helm.WheelAngle < exiting);
    }

    [TestMethod]
    public void MouseSettlesAtTargetAndAxisTemporarilyTakesPriority()
    {
        var helm = HelmDynamics.CreateDefault();
        var grab = new HelmInput(Tick, HasWheelTarget: true, WheelTarget: .60f, SpeedNorm: 1f);
        for (int i = 0; i < 180; i++)
        {
            helm.Step(grab);
            if (i >= 149) Assert.AreEqual(.60f, helm.WheelAngle, .04f);
        }
        float prior = helm.WheelAngle;
        for (int i = 0; i < 20; i++) helm.Step(grab with { SteerInput = -1f });
        Assert.AreEqual(-1f, helm.SteerDemand);
        Assert.IsTrue(helm.WheelAngle < prior - .10f);
        for (int i = 0; i < 180; i++) helm.Step(grab);
        Assert.AreEqual(.60f, helm.WheelAngle, .04f);
    }

    [DataTestMethod]
    [DataRow(30)]
    [DataRow(60)]
    [DataRow(120)]
    public void FullSpeedReleaseMeetsOvershootAndSettlingLimits(int hz)
    {
        foreach (float tension in new[] { 0f, .5f, 1f })
        foreach (int side in new[] { -1, 1 })
        {
            var full = MeasureTurn(hz, speed: 1f, tension, side);
            Assert.IsTrue(full.WheelOvershoot <= .06f && full.RudderOvershoot <= .04f, $"{hz} Hz / {tension} / {side}: {full}");
            Assert.IsTrue(full.SettleTime <= 2.60f, $"{hz} Hz / {tension} / {side}: {full}");
            if (hz != 60) continue;
            var low = MeasureTurn(hz, speed: .1f, tension, side);
            Assert.IsTrue(full.LockTime - low.LockTime >= .10f);
            Assert.IsTrue(low.SettleTime - full.SettleTime >= 1f);
            Assert.IsTrue(full.RudderTime <= 1.4f);
        }
    }

    private static (float LockTime, float RudderTime, float SettleTime, float WheelOvershoot, float RudderOvershoot)
        MeasureTurn(int hz, float speed, float tension, int side)
    {
        var helm = HelmDynamics.CreateDefault();
        var input = new HelmInput(1f / hz, side, SpeedNorm: speed, Tension: tension);
        float wheelTime = float.PositiveInfinity, rudderTime = float.PositiveInfinity;
        float wheelPeak = 0f, rudderPeak = 0f;
        int lastMoving = 0;
        for (int i = 1; i <= 4 * hz; i++)
        {
            helm.Step(input);
            if (side * helm.WheelAngle == 1f) wheelTime = Math.Min(wheelTime, i * input.Dt);
            if (side * helm.RudderAngle >= .9f) rudderTime = Math.Min(rudderTime, i * input.Dt);
        }
        for (int i = 1; i <= 6 * hz; i++)
        {
            helm.Step(input with { SteerInput = 0f });
            wheelPeak = Math.Max(wheelPeak, -side * helm.WheelAngle);
            rudderPeak = Math.Max(rudderPeak, -side * helm.RudderAngle);
            if (MathF.Abs(helm.WheelAngle) > SettleAngle || MathF.Abs(helm.RudderAngle) > SettleAngle ||
                MathF.Abs(helm.WheelVelocity) > SettleVelocity) lastMoving = i;
        }
        float settled = lastMoving <= (6f - .5f) * hz ? (lastMoving + 1) * input.Dt : float.PositiveInfinity;
        return (wheelTime, rudderTime, settled, wheelPeak, rudderPeak);
    }

    [TestMethod]
    public void RescueAssistAcceleratesReturnAndStopReleasesImmediately()
    {
        foreach (int side in new[] { -1, 1 })
        {
            var assisted = HelmDynamics.CreateDefault();
            var unassisted = HelmDynamics.Create(HelmSettings.Default with { RescueAssistMultiplier = 1f });
            assisted.Reset(side * .7f);
            unassisted.Reset(side * .7f);
            var command = new HelmInput(Tick, -side, SpeedNorm: 1f);
            assisted.Step(command);
            unassisted.Step(command);
            Assert.IsTrue(-side * assisted.WheelVelocity > -side * unassisted.WheelVelocity);
            assisted.Reset(side);
            assisted.Step(command);
            Assert.IsTrue(MathF.Abs(assisted.WheelAngle) < 1f);
        }
    }

    [TestMethod]
    public void ReversalCrossesBothFlanksBeforeRudderFollows()
    {
        var input = new HelmInput(Tick, 1f, SpeedNorm: 1f);
        var helm = HelmDynamics.CreateDefault();
        for (int i = 0; i < 240; i++)
        {
            helm.Step(input);
            Assert.AreEqual(0f, helm.SlackClunk01);
        }
        int clunks = 0;
        for (int i = 1; i <= 9; i++)
        {
            helm.Step(input with { SteerInput = -1f });
            Assert.IsTrue(helm.WheelAngle < 1f);
            if (i <= 3) Assert.AreEqual(1f, helm.RudderAngle, .001f);
            if (helm.SlackClunk01 > 0f) clunks++;
        }
        Assert.AreEqual(1, clunks);
        Assert.IsTrue(helm.RudderAngle < .995f);
        VerifySingleStepCrossing(input);
    }

    private static void VerifySingleStepCrossing(HelmInput input)
    {
        var helm = HelmDynamics.Create(HelmSettings.Default with { SlackHalfWidth = .0005f });
        var rigid = HelmDynamics.Create(HelmSettings.Default with { SlackHalfWidth = 0f });
        for (int i = 0; i < 240; i++)
        {
            helm.Step(input);
            rigid.Step(input);
        }
        var reverse = input with { Dt = .05f, SteerInput = -1f };
        helm.Step(reverse);
        rigid.Step(reverse);
        Assert.IsTrue(helm.SlackClunk01 > 0f);
        Assert.AreEqual(0f, rigid.SlackClunk01);
        float response = 1f - MathF.Exp(-HelmSettings.Default.RudderLagRate * reverse.Dt);
        Assert.AreEqual(1f + (rigid.WheelAngle - 1f) * response, rigid.RudderAngle, 1e-6f);
    }

    [TestMethod]
    public void StormKickUsesLocalRollAndVisualJitterDoesNotSteer()
    {
        var calm = HelmDynamics.CreateDefault();
        var storm = HelmDynamics.CreateDefault();
        var flipped = HelmDynamics.CreateDefault();
        var noJitter = HelmDynamics.Create(HelmSettings.Default with { MaxVisualJitterDeg = 0f });
        var input = new HelmInput(Tick, SpeedNorm: 1f);
        double calmEnergy = 0d, stormEnergy = 0d;
        for (int i = 0; i < 300; i++)
        {
            var sample = input with { HullRollVel = i == 0 ? 0f : .08f };
            var heavy = sample with { SeaState = 1f };
            calm.Step(sample);
            storm.Step(heavy);
            flipped.Step(heavy with { HullRollVel = -sample.HullRollVel });
            noJitter.Step(heavy);
            Assert.AreEqual(noJitter.WheelAngle, storm.WheelAngle);
            Assert.AreEqual(noJitter.RudderAngle, storm.RudderAngle);
            Assert.AreEqual(-storm.WheelAngle, flipped.WheelAngle);
            Assert.IsTrue(MathF.Abs(storm.VisualJitterDeg) <= 4f);
            calmEnergy += calm.VisualJitterDeg * calm.VisualJitterDeg;
            stormEnergy += storm.VisualJitterDeg * storm.VisualJitterDeg;
            if (i != 1) continue;
            Assert.AreEqual(.40f, calm.KickImpulse01, .005f);
            Assert.AreEqual(1f, storm.KickImpulse01);
            Assert.IsTrue(storm.WheelAngle < 0f);
        }
        Assert.IsTrue(stormEnergy > 20d * calmEnergy);
    }

    [TestMethod]
    public void TwoHourRunPreservesBothVibrationFrequenciesAndHandPulse()
    {
        const int frames = 432_000;
        const int window = 120 * 60;
        var helm = HelmDynamics.CreateDefault();
        var input = new HelmInput(Tick, SteerInput: .02f, SpeedNorm: 1f, SeaState: .5f, Tension: 1f);
        var early = new FrequencyWindow();
        var late = new FrequencyWindow();
        for (int i = 0; i < frames; i++)
        {
            float wheel = helm.WheelAngle;
            float velocity = helm.WheelVelocity;
            helm.Step(input);
            if (i >= window && i < frames - window) continue;
            double hand = HandPulse(helm.WheelVelocity, velocity, wheel);
            if (i < window) early.Add(helm.VisualJitterDeg, hand, i);
            else late.Add(helm.VisualJitterDeg, hand, i);
        }
        early.Verify(window);
        late.Verify(window);
    }

    private static double HandPulse(float velocity, float previous, float wheel)
    {
        var tuning = HelmSettings.Default;
        double damping = tuning.BaseDamping * (1f - tuning.TensionDampingDrop);
        double restoringTorque = (tuning.BaseReturnStiffness + tuning.WaterResistance) * wheel;
        double playerTorque = (velocity - previous) * tuning.Inertia / Tick + restoringTorque + damping * previous;
        float assist = wheel < 0f ? tuning.RescueAssistMultiplier : 1f;
        return playerTorque / (.02f * tuning.PlayerStrength * assist) - .90d;
    }

    private sealed class FrequencyWindow
    {
        private Sinusoid _mid = new(18.5d);
        private Sinusoid _high = new(41.5d);
        private Sinusoid _hand = new(7d);

        internal void Add(double jitter, double hand, int frame)
        {
            double time = (frame + 1) / 60d;
            _mid.Add(jitter, time);
            _high.Add(jitter, time);
            _hand.Add(hand, time);
        }

        internal void Verify(int samples)
        {
            Assert.IsTrue(_mid.Amplitude(samples) > .60d);
            Assert.IsTrue(_high.Amplitude(samples) > .40d);
            Assert.AreEqual(.10d, _hand.Amplitude(samples), .002d);
        }
    }

    private struct Sinusoid(double rate)
    {
        private double _sine, _cosine;

        internal void Add(double sample, double time)
        {
            var (sine, cosine) = Math.SinCos(rate * time);
            _sine += sample * sine;
            _cosine += sample * cosine;
        }

        internal readonly double Amplitude(int samples) => 2d * Math.Sqrt(_sine * _sine + _cosine * _cosine) / samples;
    }

    [TestMethod]
    public void WarmedStepAllocatesNothingAcrossActivePaths()
    {
        var helm = HelmDynamics.CreateDefault();
        for (int i = 0; i < 100_000; i++) helm.Step(AllocationSample(i));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) helm.Step(AllocationSample(i));
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(0L, bytes);
    }

    [TestMethod]
    public void ReportWarmedStepTiming()
    {
        const int batchSize = 10_000;
        const double SanityBudgetMillisecondsPerStep = 0.05;
        var helm = HelmDynamics.CreateDefault();
        var batches = new double[100];
        for (int i = 0; i < 100_000; i++) helm.Step(AllocationSample(i));
        for (int i = 0; i < batches.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int j = 0; j < batchSize; j++) helm.Step(AllocationSample(j));
            batches[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / batchSize;
        }
        Array.Sort(batches);
        double p99 = batches[98];
        Console.WriteLine($"HelmDynamics warmed batch P99: {p99:F6} ms/step");
        Assert.IsTrue(p99 <= SanityBudgetMillisecondsPerStep,
            $"Warmed P99 was {p99:F6} ms/step, above the {SanityBudgetMillisecondsPerStep:F3} ms sanity budget.");
    }

    private static HelmInput AllocationSample(int i) => (i / 150 % 6) switch
    {
        0 => new(Tick, 1f),
        1 => new(Tick),
        2 => new(Tick, -1f, SpeedNorm: 1f),
        3 => new(Tick, 1f, SpeedNorm: 1f),
        4 => new(Tick, SpeedNorm: 1f, SeaState: 1f, HullRollVel: (i & 1) == 0 ? 1f : -1f),
        _ => new(Tick, HasWheelTarget: true, WheelTarget: .6f, SpeedNorm: 1f, Tension: 1f),
    };
}
