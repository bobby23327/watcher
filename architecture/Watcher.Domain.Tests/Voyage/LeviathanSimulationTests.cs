using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Voyage;

namespace Watcher.Domain.Tests.Voyage;

[TestClass]
public sealed class LeviathanSimulationTests
{
    [TestMethod]
    public void BeaconWakesOneBeastAndPresentsOneSafeInauguralBreach()
    {
        var rig = new Rig(lit: false);
        rig.Tick(120f, progression: new(false, 3, true, true, 55f, 1f, 3, 1f));
        Assert.AreEqual(0, rig.Simulation.Escalation.TargetBeastCount);
        Assert.AreEqual(0, rig.Simulation.ActiveCount);
        Assert.AreEqual(0, rig.World.SiteQueries);
        Assert.AreEqual(0, rig.History.Count);

        rig.Tick(0f, progression: Progression(true));
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        var awakened = rig.SingleEvent(LeviathanEventKind.Awakened);
        var boil = rig.SingleEvent(LeviathanEventKind.PreBreachBoil);
        Assert.IsTrue(awakened.IsInaugural);
        Assert.IsTrue(boil.IsInaugural);
        Assert.AreEqual(awakened.BeastId, boil.BeastId);
        Assert.AreEqual(awakened.SimulationTimeSeconds, boil.SimulationTimeSeconds);
        Assert.IsTrue(awakened.ChartX is >= 290f and <= 350f);
        Assert.AreEqual(0f, awakened.ChartZ, 1e-4f);
        Assert.AreEqual(LeviathanBreachPhase.PreBreachBoil, rig.View().BreachPhase);
        rig.Tick(10f);
        Assert.IsTrue(rig.SingleEvent(LeviathanEventKind.SplashdownImpact).IsInaugural);
        rig.Simulation.ClearAll();
        rig.Tick(0f);
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.Awakened));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AlreadyLitSessionSpawnsOnItsFirstStep(bool freeRoam)
    {
        var rig = new Rig(lit: true, freeRoam: freeRoam);
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.Awakened));
    }

    [TestMethod]
    public void AShallowChartDefersTheDebutUntilDeepWaterIsAvailable()
    {
        var rig = new Rig(lit: false);
        rig.World.DepthMeters = 8f;
        rig.Tick(0f, progression: Progression(true));
        Assert.AreEqual(1, rig.Simulation.Escalation.TargetBeastCount);
        Assert.AreEqual(0, rig.Simulation.ActiveCount);
        Assert.AreEqual(0, rig.History.Count);
        rig.World.DepthMeters = 100f;
        rig.Tick(2f);
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        Assert.IsTrue(rig.SingleEvent(LeviathanEventKind.Awakened).IsInaugural);
    }

    [DataTestMethod]
    [DataRow(0, 0f, false, 1)]
    [DataRow(0, 1.99f, false, 1)]
    [DataRow(0, 2f, false, 2)]
    [DataRow(1, 0f, false, 2)]
    [DataRow(0, 4.99f, false, 2)]
    [DataRow(0, 5f, false, 3)]
    [DataRow(2, 0f, false, 3)]
    [DataRow(3, 60f, false, 3)]
    [DataRow(0, 0f, true, 3)]
    public void ProgressionMilestonesSetTheRequestedPopulation(int cores, float minutes, bool raceHome, int count)
    {
        var rig = new Rig();
        rig.Tick(0f, progression: new(true, cores, raceHome, false, minutes, 0f));
        Assert.AreEqual(count, rig.Simulation.Escalation.TargetBeastCount);
        Assert.AreEqual(count, rig.Simulation.ActiveCount);
    }

    [TestMethod]
    public void FreeRoamEscalatesByActiveTimeWithoutCampaignMilestones()
    {
        var settings = LeviathanSettings.Default;
        var raceHome = new LeviathanProgressionInput(true, 3, true, false, 0f, 0f);
        var campaign = LeviathanEscalationEvaluator.Evaluate(settings, raceHome);
        Assert.AreEqual(3, campaign.TargetBeastCount);
        Assert.AreEqual(1f, campaign.Escalation01);

        var roaming = raceHome with { IsFreeRoam = true };
        var initial = LeviathanEscalationEvaluator.Evaluate(settings, roaming);
        Assert.AreEqual(1, initial.TargetBeastCount);
        Assert.AreEqual(0f, initial.Escalation01);
        Assert.AreEqual(2, LeviathanEscalationEvaluator.Evaluate(settings,
            roaming with { ActiveMinutesSinceLit = settings.EscalationMidMinutes }).TargetBeastCount);
        Assert.AreEqual(campaign, LeviathanEscalationEvaluator.Evaluate(settings,
            roaming with { ActiveMinutesSinceLit = settings.EscalationPeakMinutes }));
    }

    [TestMethod]
    public void EngineNoiseModestlyIncreasesPatrolApproachSpeed()
    {
        var quiet = new Rig();
        var loud = new Rig();
        var start = quiet.View();
        quiet.Tick(0.5f);
        loud.Tick(0.5f, engineNoise: 1f);
        float quietTravel = PatrolTravel(start, quiet.View());
        float loudTravel = PatrolTravel(start, loud.View());
        Assert.IsTrue(loudTravel > quietTravel * 1.05f && loudTravel <= quietTravel * 1.16f);
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, loud.View().Action);
    }

    private static float PatrolTravel(LeviathanAgentView from, LeviathanAgentView to) =>
        Vector2.Distance(new(from.ChartX, from.ChartZ), new(to.ChartX, to.ChartZ));

    [TestMethod]
    public void PopulationAdvancesAcrossThresholdsAndRespectsDebugCountAndLock()
    {
        var rig = new Rig();
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        rig.Tick(0f, progression: Progression(true) with { CoresCollected = 1 });
        Assert.AreEqual(2, rig.Simulation.ActiveCount);
        rig.Tick(0f, progression: Progression(true) with { IsRaceHome = true });
        Assert.AreEqual(3, rig.Simulation.ActiveCount);
        rig.Tick(0f, progression: Progression(true) with { DebugForcedCount = 1 });
        Assert.AreEqual(1, rig.Simulation.ActiveCount);
        rig.Tick(0f, progression: Progression(false) with { DebugForcedCount = 3 });
        Assert.AreEqual(0, rig.Simulation.ActiveCount);
    }

    [TestMethod]
    public void CooldownRangesDecreaseMonotonicallyToTheHardFloors()
    {
        var settings = LeviathanSettings.Default;
        var previous = LeviathanEscalationEvaluator.Evaluate(settings, Progression(true));
        Assert.AreEqual(16f, previous.BreachIntervalMinSeconds);
        Assert.AreEqual(26f, previous.BreachIntervalMaxSeconds);
        Assert.AreEqual(9.5f, previous.GlobalMinBreachGapSeconds);
        for (int i = 1; i <= 100; i++)
        {
            var state = LeviathanEscalationEvaluator.Evaluate(settings, Progression(true) with
            {
                DebugEscalationOverride = i / 100f,
            });
            Assert.IsTrue(state.BreachIntervalMinSeconds <= previous.BreachIntervalMinSeconds);
            Assert.IsTrue(state.BreachIntervalMaxSeconds <= previous.BreachIntervalMaxSeconds);
            Assert.IsTrue(state.GlobalMinBreachGapSeconds <= previous.GlobalMinBreachGapSeconds);
            Assert.IsTrue(state.Aggression01 > previous.Aggression01);
            previous = state;
        }

        Assert.AreEqual(9f, previous.BreachIntervalMinSeconds);
        Assert.AreEqual(14f, previous.BreachIntervalMaxSeconds);
        Assert.AreEqual(5f, previous.GlobalMinBreachGapSeconds);
    }

    [TestMethod]
    public void ThreeLateBeastsStaggerEveryBreachAndRespectTheirOwnCooldown()
    {
        var rig = new Rig();
        var progression = Progression(true) with { IsRaceHome = true };
        for (int i = 0; i < 18_000; i++) rig.Tick(0.05f, environment: 1f, progression: progression);
        var boils = rig.History.Where(item => item.Kind == LeviathanEventKind.PreBreachBoil).ToArray();
        Assert.IsTrue(boils.Length > 20);
        Assert.AreEqual(3, boils.Select(item => item.BeastId).Distinct().Count());
        foreach (var beast in boils.GroupBy(item => item.BeastId))
            AssertGaps(beast, LeviathanSettings.MinBreachCooldownFloorSeconds);
        AssertGaps(boils, LeviathanSettings.MinGlobalBreachGapFloorSeconds);
        AssertGaps(rig.History.Where(item => item.Kind == LeviathanEventKind.BreachErupt),
            LeviathanSettings.MinGlobalBreachGapFloorSeconds);
        AssertGaps(rig.History.Where(item => item.Kind == LeviathanEventKind.SplashdownImpact),
            LeviathanSettings.MinGlobalBreachGapFloorSeconds);
    }

    [TestMethod]
    public void ThreeBeastsAtPeakRespectTheHardFloorsForEveryAttackStart()
    {
        const float stepSeconds = 0.125f;
        var rig = new Rig();
        rig.Simulation.ApplySettings(LeviathanSettings.Default with { LateBreachIntervalSeconds = new(9f, 9f) });
        var progression = Progression(true) with { IsRaceHome = true };
        Span<LeviathanAgentView> views = stackalloc LeviathanAgentView[LeviathanSettings.HardBeastLimit];
        Span<LeviathanActionKind> previousActions = stackalloc LeviathanActionKind[views.Length];
        previousActions.Clear();
        var lastPersonalAttackAt = new Dictionary<ulong, float>();
        float lastGlobalAttackAt = float.NegativeInfinity;
        int attacks = 0;
        for (int frame = 1; frame <= 4_800; frame++)
        {
            rig.Tick(stepSeconds, environment: stepSeconds * 20f, progression: progression);
            float time = frame * stepSeconds;
            int count = rig.Simulation.CopyViews(views);
            for (int i = 0; i < count; i++)
            {
                var view = views[i];
                if (!AttackStarted(in view, ref previousActions[i])) continue;
                if (lastPersonalAttackAt.TryGetValue(view.BeastId, out float previous))
                    Assert.IsTrue(time - previous >= 9f, $"Beast {view.BeastId} attacked at {time} after {previous}.");
                Assert.IsTrue(time - lastGlobalAttackAt >= 5f, $"Attacks at {lastGlobalAttackAt} and {time}.");
                lastPersonalAttackAt[view.BeastId] = lastGlobalAttackAt = time;
                attacks++;
            }
        }
        Assert.AreEqual(3, lastPersonalAttackAt.Count);
        Assert.IsTrue(attacks >= 75, $"Expected frequent attacks over 600 seconds, got {attacks}.");
    }

    private static bool AttackStarted(in LeviathanAgentView view, ref LeviathanActionKind previousAction)
    {
        bool started = view.Action switch
        {
            LeviathanActionKind.PatrolSubmerged or LeviathanActionKind.RetreatDive => false,
            LeviathanActionKind.UnderHullStalk => previousAction != view.Action,
            _ => view.ActionProgress == 0f,
        };
        previousAction = view.Action;
        return started;
    }

    [TestMethod]
    public void ForcedActionsAlsoRespectLiveGlobalGapAndPersonalFloor()
    {
        var rig = new Rig();
        var progression = Progression(true) with { DebugEscalationOverride = 1f };
        rig.Tick(0f, progression: progression);
        rig.Force(LeviathanActionKind.TailSlap);
        rig.Tick(2f);
        rig.Tick(6.75f);
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
        Assert.IsFalse(rig.TryForce(LeviathanActionKind.TailSlap, out _));
        rig.Tick(0.25f);
        Assert.IsTrue(rig.TryForce(LeviathanActionKind.TailSlap, out _));
        rig.Tick(4.75f, progression: progression with { DebugForcedCount = 2 });
        Assert.AreEqual(2, rig.Simulation.ActiveCount);
        Assert.IsFalse(rig.TryForce(LeviathanActionKind.TailSlap, out _));
        rig.Tick(0.25f);
        Assert.IsTrue(rig.TryForce(LeviathanActionKind.TailSlap, out _));
    }

    [TestMethod]
    public void RetuningTheWindupPreservesTheGapBetweenOneBeastsImpacts()
    {
        var rig = new Rig();
        var settings = LeviathanSettings.Default with
        {
            LateBreachIntervalSeconds = new(14f, 14f), PreBreachBoilSeconds = new(1f, 1f),
        };
        rig.Simulation.ApplySettings(settings with { PreBreachBoilSeconds = new(4f, 4f) });
        rig.Tick(0f, progression: Progression(true) with { DebugEscalationOverride = 1f });
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(11f);
        rig.Simulation.ApplySettings(settings);
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
        Assert.IsFalse(rig.TryForce(LeviathanActionKind.BreachSlam, out _, x: 95f, dx: 0f, dz: 1f));
        rig.Tick(1.1f);
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(8f);
        Assert.AreEqual(2, rig.Count(LeviathanEventKind.SplashdownImpact));
        AssertGaps(rig.History.Where(item => item.Kind == LeviathanEventKind.SplashdownImpact),
            LeviathanSettings.MinBreachCooldownFloorSeconds);
    }

    [TestMethod]
    public void ArcMatchesGravityAndBothWaterlineRoots()
    {
        var arc = new LeviathanBreachTrajectory(3f, 22f, 11f, 10.6f, 0.56f);
        Assert.AreEqual(-3f, arc.Sample(0f).HeightMeters);
        Assert.AreEqual(0f, arc.Sample(arc.EruptionSeconds).HeightMeters);
        Assert.AreEqual(0f, arc.Sample(arc.SplashdownSeconds).HeightMeters);
        Assert.IsTrue(arc.ApexHeightMeters is > 14f and <= 21f);
        var apex = arc.Sample(arc.ApexSeconds);
        Assert.AreEqual(0f, apex.VerticalSpeedMps, 1e-5f);
        Assert.AreEqual(0f, apex.PitchRadians, 1e-5f);
        Assert.AreEqual(0.56f, apex.RollRadians, 1e-5f);
        for (int i = 1; i <= 20; i++)
        {
            float t = arc.SplashdownSeconds * (i / 20f);
            var pose = arc.Sample(t);
            Assert.AreEqual(-3f + 22f * t - 0.5f * 10.6f * t * t, pose.HeightMeters, 1e-5f);
            Assert.AreEqual(t * 11f, pose.TravelMeters, 1e-5f);
            Assert.AreEqual(MathF.Atan2(22f - 10.6f * t, 11f), pose.PitchRadians, 1e-5f);
        }
        Assert.IsTrue(arc.Sample(0f).FlukeAmplitude > apex.FlukeAmplitude);
        Assert.IsTrue(arc.Sample(arc.SplashdownSeconds).FlukeAmplitude > apex.FlukeAmplitude);
    }

    [TestMethod]
    public void BreachUpdatesAllFourPhasesAndHitsWaterWithAnAnalyticRingPayload()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(0f);
        var boil = rig.SingleEvent(LeviathanEventKind.PreBreachBoil);
        var arc = ArcFor(boil.SeedFraction);
        var phases = new HashSet<LeviathanBreachPhase>();
        float peak = 0f;
        for (int i = 0; i < 440; i++)
        {
            rig.Tick(0.025f);
            var view = rig.View();
            phases.Add(view.BreachPhase);
            AssertPose(view, arc);
            peak = MathF.Max(peak, view.HeightMeters);
        }

        Assert.IsTrue(peak is > 14f and <= 21f);
        CollectionAssert.AreEquivalent(Enum.GetValues<LeviathanBreachPhase>(), phases.ToArray());
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
        Assert.IsTrue(rig.View().IsSubmerged);
        AssertBreachImpact(rig, boil, arc);
    }

    [TestMethod]
    public void ACoarseStepCrossesTheBreachBoundariesInOrderExactlyOnce()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(12f, environment: 240f);
        CollectionAssert.AreEqual(new[]
        {
            LeviathanEventKind.PreBreachBoil, LeviathanEventKind.BreachErupt, LeviathanEventKind.SplashdownImpact,
            LeviathanEventKind.DistantVocalCall,
        }, rig.History.Select(item => item.Kind).ToArray());
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
        rig.Tick(10f);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.SplashdownImpact));
    }

    [TestMethod]
    public void TailTelegraphHoldsForRealTimeThenEmitsADirectedWave()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.TailSlap);
        rig.Tick(1.69f, environment: 100f);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.TailSlapTelegraph));
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.TailSlapImpact));
        Assert.IsTrue(rig.View().IsVisible);
        rig.Tick(0.02f);
        var hit = rig.SingleEvent(LeviathanEventKind.TailSlapImpact);
        Assert.AreEqual(1.7d, hit.SimulationTimeSeconds, 1e-6);
        Assert.AreEqual(-1f, hit.DirX);
        Assert.AreEqual(0f, hit.DirZ);
        Assert.IsTrue(hit.WaveHeightMeters > 3f && hit.WaveSpeedMps > 16f && hit.WaveHalfThicknessMeters > 0f);
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        rig.Tick(4f);
        Assert.AreEqual(LeviathanActionKind.PatrolSubmerged, rig.View().Action);
    }

    [TestMethod]
    public void BubbleNetFollowsTheChosenRadiusAndFormsAVortexAfter32Tenths()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.BubbleNetVortex, x: 62f);
        for (int i = 0; i < 100 && rig.Count(LeviathanEventKind.BubbleNetStart) == 0; i++) rig.Tick(0.05f);
        var start = rig.SingleEvent(LeviathanEventKind.BubbleNetStart);
        Assert.IsTrue(start.RadiusMeters is >= 38f and <= 48f);
        float initialZ = rig.View().ChartZ;
        for (int i = 0; i < 40; i++) rig.Tick(0.05f);
        var orbit = rig.View();
        Assert.AreEqual(start.RadiusMeters, MathF.Sqrt(orbit.ChartX * orbit.ChartX + orbit.ChartZ * orbit.ChartZ), 1e-4f);
        Assert.IsTrue(MathF.Abs(orbit.ChartZ - initialZ) > 20f);
        Assert.IsTrue(orbit.IsSubmerged);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.VortexFormed));
        rig.Tick(2f);
        var vortex = rig.SingleEvent(LeviathanEventKind.VortexFormed);
        Assert.AreEqual(3.2d, vortex.SimulationTimeSeconds - start.SimulationTimeSeconds, 1e-6);
        Assert.AreEqual(0f, vortex.ChartX);
        Assert.AreEqual(0f, vortex.ChartZ);
        Assert.AreEqual(start.RadiusMeters, vortex.RadiusMeters);
    }

    [TestMethod]
    public void LateBubbleNetCanChainIntoBreachOnTheSameBeastsNextTurn()
    {
        var rig = new Rig();
        rig.Simulation.ApplySettings(LeviathanSettings.Default with { BubbleNetBreachComboChance = 1f });
        rig.Tick(0f, progression: Progression(true) with { DebugEscalationOverride = 1f });
        rig.Force(LeviathanActionKind.BubbleNetVortex, x: 62f);
        for (int i = 0; i < 179; i++) rig.Tick(0.05f);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.PreBreachBoil));
        for (int i = 0; i < 80; i++) rig.Tick(0.05f);
        var vortex = rig.SingleEvent(LeviathanEventKind.VortexFormed);
        var boil = rig.SingleEvent(LeviathanEventKind.PreBreachBoil);
        Assert.AreEqual(vortex.BeastId, boil.BeastId);
        Assert.IsTrue(boil.SimulationTimeSeconds is >= LeviathanSettings.MinBreachCooldownFloorSeconds and < 13d);
    }

    [DataTestMethod]
    [DataRow(90f, 8f)]
    [DataRow(180f, 14f)]
    public void CoarseSurgeStepSweepsThroughMistAndBoatImpactRadii(float approachMeters, float stepSeconds)
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.SurfaceSurge, x: approachMeters);
        rig.Simulation.AutoScheduleEnabled = false;
        rig.Tick(stepSeconds);
        var mist = rig.SingleEvent(LeviathanEventKind.SurgeBlowMist);
        var hit = rig.SingleEvent(LeviathanEventKind.SurgeBoatImpact);
        Assert.AreEqual(24f, mist.ChartX, 0.001f);
        Assert.AreEqual(10f, hit.ChartX, 0.001f);
        Assert.IsTrue(mist.SimulationTimeSeconds < hit.SimulationTimeSeconds);
        Assert.IsTrue(mist.Intensity > 0f && mist.SplashHeightMeters > 0f);
        rig.Tick(8f);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.SurgeBlowMist));
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.SurgeBoatImpact));
    }

    [TestMethod]
    public void UnderHullStalkReportsItsBackDepthOnlyWithinTheSonarRadius()
    {
        var rig = new Rig();
        Assert.IsFalse(rig.Simulation.SampleFalseBottomDepth(0f, 0f, out _));
        rig.Force(LeviathanActionKind.UnderHullStalk, x: 54f);
        Assert.IsFalse(rig.Simulation.SampleFalseBottomDepth(0f, 0f, out _));
        rig.Tick(3.5f);
        var view = rig.View();
        Assert.AreEqual(LeviathanActionKind.UnderHullStalk, view.Action);
        Assert.AreEqual(0f, view.ChartX, 0.001f);
        Assert.IsTrue(rig.History.Any(item => item.Kind == LeviathanEventKind.DistantVocalCall && item.Intensity == 0.42f));
        Assert.IsTrue(rig.Simulation.SampleUnderHullDepthOverride(18f, 0f, out float back));
        Assert.IsTrue(back is >= 4.8f and <= 9.5f);
        Assert.AreEqual(-view.HeightMeters - view.BodyLengthMeters * 0.066f, back, 1e-5f);
        Assert.IsFalse(rig.Simulation.SampleFalseBottomDepth(18.1f, 0f, out _));
        rig.Tick(0.5f, boatX: 5f);
        Assert.IsTrue(rig.Simulation.SampleFalseBottomDepth(5f, 0f, out _));
        rig.Tick(5f, boatX: 5f);
        Assert.IsFalse(rig.Simulation.SampleFalseBottomDepth(5f, 0f, out _));
    }

    [TestMethod]
    public void AShallowStripBlocksBothTheInitialPlanAndAnActiveSurge()
    {
        var rig = new Rig();
        rig.World.ShallowStripEnabled = true;
        Assert.IsFalse(rig.TryForce(LeviathanActionKind.SurfaceSurge, out _, x: 90f));
        rig.World.ShallowStripEnabled = false;
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 90f);
        rig.World.ShallowStripEnabled = true;
        rig.Tick(5f);
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        Assert.IsTrue(rig.View().ChartX > Sea.ShallowMaxX);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.SurgeBoatImpact));
        rig.Tick(3f);
        Assert.IsTrue(rig.View().ChartX > 90f);
    }

    [TestMethod]
    public void DeterrenceTurnsAlongABerthBoundaryWhenTheDirectRetreatIsBlocked()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.TailSlap);
        rig.World.BerthEdgeX = 92f;
        rig.Simulation.NotifyHornPulse(30f, 0f);
        rig.Tick(0.1f);
        rig.Tick(1f);
        var retreat = rig.View();
        Assert.AreEqual(LeviathanActionKind.RetreatDive, retreat.Action);
        Assert.IsTrue(retreat.ChartX < rig.World.BerthEdgeX && MathF.Abs(retreat.ChartZ) > 3f);
    }

    [TestMethod]
    public void LightNeedsContinuousAimAndResistanceExpiresBetweenAttacks()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 45f);
        rig.Tick(0.7f, light: true);
        rig.Tick(0.05f, light: true, beamX: -1f);
        rig.Tick(0.7f, light: true);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.DeterredByLight));
        rig.Tick(0.66f, light: true);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.DeterredByLight));
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        rig.Tick(16f);
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 45f);
        rig.Tick(1.5f, light: true);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.DeterredByLight));
        Assert.AreEqual(LeviathanActionKind.SurfaceSurge, rig.View().Action);
        rig.Tick(7f);
        rig.Tick(10f);
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 45f);
        rig.Tick(1.4f, light: true, beamX: -1f, irradiance: 1f);
        Assert.AreEqual(2, rig.Count(LeviathanEventKind.DeterredByLight));
    }

    [DataTestMethod]
    [DataRow(-0.33f, 26f, 65f, true)]
    [DataRow(0.33f, 26f, 65f, false)]
    [DataRow(-0.13f, 26f, 65f, true)]
    [DataRow(-0.13f, 8f, 65f, false)]
    [DataRow(-0.33f, 26f, 40f, false)]
    public void MountedBeamUsesWorldHeightPitchAndAuthoredCone(float verticalDirection, float halfAngle,
        float rangeMeters, bool deterrenceExpected)
    {
        var rig = new Rig();
        rig.World.SurfaceLevel = 20f;
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 42f);
        var beam = new LeviathanSearchlightBeam(new(0f, 23.5f, 0f), new(1f, verticalDirection, 0f), rangeMeters, halfAngle);
        rig.Tick(1.36f, light: true, beam: beam);
        Assert.AreEqual(deterrenceExpected ? 1 : 0, rig.Count(LeviathanEventKind.DeterredByLight));
    }

    [TestMethod]
    public void MountedBeamRangeIncludesTheVerticalSeparation()
    {
        var rig = new Rig();
        rig.Simulation.ApplySettings(LeviathanSettings.Default with { MinSearchlightIrradiance01 = 0.01f });
        rig.World.SurfaceLevel = 20f;
        rig.Force(LeviathanActionKind.SurfaceSurge, x: 62f);
        var beam = new LeviathanSearchlightBeam(new(0f, 40f, 0f), new(62f, -30.5f, 0f), 65f, 26f);
        rig.Tick(1.36f, light: true, beam: beam);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.DeterredByLight));
    }

    [TestMethod]
    public void LightDeflectsAnAscendingWindupBeforeTheBeastErupts()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(0f);
        rig.Tick(1.36f, light: true, irradiance: 0.9f);
        Assert.IsTrue(rig.SingleEvent(LeviathanEventKind.DeterredByLight).DirX > 0f);
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        rig.Tick(6f);
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.BreachErupt));
        Assert.AreEqual(0, rig.Count(LeviathanEventKind.SplashdownImpact));
    }

    [TestMethod]
    public void HornRangeIntensityAndResistanceControlDeterrence()
    {
        var rig = new Rig();
        rig.Force(LeviathanActionKind.TailSlap);
        rig.Simulation.NotifyHornPulse(0f, 0f);
        rig.Simulation.NotifyHornPulse(30f, 0f, 0.25f);
        rig.Tick(0.1f);
        Assert.AreEqual(LeviathanActionKind.TailSlap, rig.View().Action);
        rig.Simulation.NotifyHornPulse(30f, 0f, 1f);
        rig.Simulation.NotifyHornPulse(31f, 0f);
        rig.Tick(0.1f);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.DeterredByHorn));
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        rig.Tick(18f);
        rig.Force(LeviathanActionKind.TailSlap);
        rig.Simulation.NotifyHornPulse(30f, 0f);
        rig.Tick(1.8f);
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.DeterredByHorn));
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.TailSlapImpact));
        rig.Tick(17f);
        rig.Force(LeviathanActionKind.TailSlap);
        rig.Simulation.NotifyHornPulse(40f, 0f, 0.8f);
        rig.Tick(0.1f);
        Assert.AreEqual(2, rig.Count(LeviathanEventKind.DeterredByHorn));
    }

    [TestMethod]
    public void DeadCalmCancelsWindupAndSuspendsHazardsWithThreeActiveBeasts()
    {
        var rig = new Rig();
        rig.Tick(0f, progression: Progression(true) with { IsRaceHome = true });
        rig.Force(LeviathanActionKind.BreachSlam, x: 95f, dx: 0f, dz: 1f);
        rig.Tick(0.3f);
        rig.Tick(25f, calm: true);
        Assert.AreEqual(LeviathanActionKind.RetreatDive, rig.View().Action);
        for (int i = 0; i < 600; i++) rig.Tick(0.5f, environment: 10f, calm: true);
        Assert.AreEqual(3, rig.Simulation.ActiveCount);
        Assert.AreEqual(1, rig.History.Count);
        Assert.IsFalse(rig.TryForce(LeviathanActionKind.TailSlap, out _));
    }

    [DataTestMethod]
    [DataRow(0f)]
    [DataRow(0.05f)]
    public void VocalCallsStartAfterUnlockAndRotateAtRestWithLowEngineNoise(float engineNoise)
    {
        const float stepSeconds = 0.125f;
        var rig = new Rig(lit: false);
        rig.Tick(120f);
        rig.Tick(0f, progression: Progression(true) with { IsRaceHome = true }, engineNoise: engineNoise);
        for (int i = 0; i < 960; i++) rig.Tick(stepSeconds, engineNoise: engineNoise);
        float intensity = 0.58f + 0.25f * rig.Simulation.Escalation.Aggression01;
        var calls = rig.History.Where(item => item.Kind == LeviathanEventKind.DistantVocalCall
            && item.Intensity == intensity).ToArray();
        Assert.IsTrue(calls.Length >= 8, $"Expected frequent calls at rest, got {calls.Length}.");
        Assert.IsTrue(calls[0].SimulationTimeSeconds - 120d is >= 2.5d and <= 6.5d);
        Assert.AreEqual(3, calls.Take(3).Select(item => item.BeastId).Distinct().Count());
        for (int i = 1; i < calls.Length; i++)
        {
            double gap = calls[i].SimulationTimeSeconds - calls[i - 1].SimulationTimeSeconds;
            Assert.IsTrue(gap >= 7d && gap < 15d + stepSeconds, $"Vocal call gap was {gap} seconds.");
            if (i >= 3) Assert.AreEqual(calls[i - 3].BeastId, calls[i].BeastId);
        }
    }

    [DataTestMethod]
    [DataRow(LeviathanActionKind.BreachSlam, 95f, 0f, 1f)]
    [DataRow(LeviathanActionKind.SurfaceSurge, 180f, -1f, 0f)]
    [DataRow(LeviathanActionKind.BubbleNetVortex, 62f, -1f, 0f)]
    public void ABeastCanVocalizeWhilePerformingAnAttack(LeviathanActionKind action, float x, float dx, float dz)
    {
        var rig = new Rig();
        rig.Force(action, x, dx, dz);
        rig.Tick(3f);
        var view = rig.View();
        var call = rig.SingleEvent(LeviathanEventKind.DistantVocalCall);
        Assert.AreEqual(action, view.Action);
        if (action == LeviathanActionKind.BreachSlam) Assert.IsTrue(view.IsAirborne);
        Assert.AreEqual(view.BeastId, call.BeastId);
        Assert.AreEqual(0.58f + 0.25f * rig.Simulation.Escalation.Aggression01, call.Intensity);
    }

    [TestMethod]
    public void ResetRewindsIdsPosesAndEventsForTheSameSeed()
    {
        var rig = new Rig(lit: false, seed: 717ul);
        var poses = Replay(rig);
        var events = rig.History.ToArray();
        rig.Simulation.Reset(938ul);
        rig.Tick(0f, progression: Progression(false));
        var different = Replay(rig);
        Assert.AreNotEqual(poses[0], different[0]);
        rig.Simulation.Reset(717ul);
        rig.History.Clear();
        rig.Tick(0f, progression: Progression(false));
        var repeated = Replay(rig);
        CollectionAssert.AreEqual(poses, repeated);
        CollectionAssert.AreEqual(events, rig.History.ToArray());
    }

    [TestMethod]
    public void InvalidSettingsAndInputsFailBeforeAnUnlockedStepMutatesState()
    {
        var settings = LeviathanSettings.Default;
        settings.Validate();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { LateBreachIntervalSeconds = new(8.9f, 14f) }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { LateGlobalBreachGapSeconds = 4.9f }).Validate());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            (settings with { BreachLaunchDepthMeters = float.NaN }).Validate());
        var rig = new Rig(lit: false);
        var input = BaseInput(Progression(true));
        Assert.ThrowsException<ArgumentException>(() => rig.Simulation.Step(input, rig.World, Array.Empty<LeviathanEvent>(), out _));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => rig.Simulation.Step(
            input with { Progression = Progression(true) with { DebugForcedCount = 4 } }, rig.World, rig.EventBuffer, out _));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => rig.Simulation.Step(
            input with { SearchlightIrradiance01 = float.NaN }, rig.World, rig.EventBuffer, out _));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => rig.Simulation.Step(
            input with { DeltaSeconds = -1f }, rig.World, rig.EventBuffer, out _));
        Assert.AreEqual(0, rig.Simulation.ActiveCount);
        Assert.AreEqual(0, rig.World.SiteQueries);
        rig.Tick(0f, progression: Progression(true));
        Assert.AreEqual(1, rig.Count(LeviathanEventKind.Awakened));
    }

    [TestMethod]
    public void MaxPopulationSteppingAndCopyingViewsAllocateZeroManagedBytes()
    {
        var simulation = new LeviathanSimulation();
        var world = new Sea();
        var input = BaseInput(Progression(true) with { IsRaceHome = true }) with
        {
            DeltaSeconds = 1f / 60f, EnvDeltaSeconds = 1f / 3f, BoatUnderway = true,
        };
        Span<LeviathanEvent> events = stackalloc LeviathanEvent[LeviathanSimulation.MaxEventsPerStep];
        Span<LeviathanAgentView> views = stackalloc LeviathanAgentView[LeviathanSettings.HardBeastLimit];
        SimulateFrames(simulation, world, input, events, views, 6_000);
        long timestamp = Stopwatch.GetTimestamp();
        long start = GC.GetAllocatedBytesForCurrentThread();
        int totalEvents = SimulateFrames(simulation, world, input, events, views, 30_000);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        double elapsed = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
        Assert.AreEqual(3, simulation.ActiveCount);
        Assert.IsTrue(totalEvents > 50);
        Assert.AreEqual(0L, bytes);
        Console.WriteLine($"30,000 steps at 60 Hz and 20x environment time: {totalEvents} events, {bytes} allocated bytes, {elapsed:F2} ms.");
    }

    private static int SimulateFrames(LeviathanSimulation simulation, Sea world, LeviathanStepInput input,
        Span<LeviathanEvent> events, Span<LeviathanAgentView> views, int frames)
    {
        int total = 0;
        for (int i = 0; i < frames; i++)
        {
            simulation.Step(input, world, events, out int count);
            simulation.CopyViews(views);
            simulation.SampleFalseBottomDepth(input.BoatChartX, input.BoatChartZ, out _);
            total += count;
        }
        return total;
    }

    private static void AssertPose(LeviathanAgentView view, LeviathanBreachTrajectory arc)
    {
        Assert.IsTrue(float.IsFinite(view.PitchRadians) && float.IsFinite(view.RollRadians)
            && float.IsFinite(view.SpineArch) && float.IsFinite(view.FlukePhase)
            && float.IsFinite(view.FlukeAmplitude) && float.IsFinite(view.HeightMeters));
        Assert.IsTrue(view.ActionProgress is >= 0f and <= 1f);
        Assert.IsTrue(view.BodyLengthMeters is >= 34f and <= 42f);
        if (view.BreachPhase != LeviathanBreachPhase.AirborneArc) return;
        var pose = arc.Sample(view.ChartZ / arc.HorizontalSpeedMps);
        Assert.AreEqual(pose.HeightMeters, view.HeightMeters, 0.001f);
        Assert.AreEqual(pose.VerticalSpeedMps, view.VelocityY, 0.001f);
        Assert.AreEqual(pose.PitchRadians, view.PitchRadians, 0.001f);
        Assert.AreEqual(pose.RollRadians, view.RollRadians, 0.001f);
        Assert.AreEqual(view.HeightMeters > 0f, view.IsAirborne);
    }

    private static void AssertBreachImpact(Rig rig, LeviathanEvent boil, LeviathanBreachTrajectory arc)
    {
        var erupt = rig.SingleEvent(LeviathanEventKind.BreachErupt);
        var hit = rig.SingleEvent(LeviathanEventKind.SplashdownImpact);
        float windup = LeviathanSettings.Default.PreBreachBoilSeconds.Sample(boil.SeedFraction);
        Assert.AreEqual(windup + arc.EruptionSeconds, erupt.SimulationTimeSeconds - boil.SimulationTimeSeconds, 1e-5);
        Assert.AreEqual(windup + arc.SplashdownSeconds, hit.SimulationTimeSeconds - boil.SimulationTimeSeconds, 1e-5);
        Assert.AreEqual(95f, hit.ChartX, 1e-4f);
        Assert.AreEqual(arc.SplashdownSeconds * arc.HorizontalSpeedMps, hit.ChartZ, 1e-4f);
        Assert.AreEqual(14f, hit.RadiusMeters);
        Assert.IsTrue(hit.ImpactEnergyJoules > 0f);
        Assert.IsTrue(hit.WaveHeightMeters is >= 4.4f and <= 6.8f);
        Assert.IsTrue(hit.WaveSpeedMps > 0f && hit.WaveHalfThicknessMeters > 0f);
        Assert.IsTrue(hit.SplashHeightMeters >= 20f && hit.SplashIntensity > 0f);
    }

    private static LeviathanBreachTrajectory ArcFor(float seed)
    {
        var s = LeviathanSettings.Default;
        return new(s.BreachLaunchDepthMeters, s.BreachVerticalSpeedMps.Sample(seed),
            s.BreachHorizontalSpeedMps.Sample(seed), s.GravityMpsSquared,
            -s.BreachRollDegrees.Sample(seed) * MathF.PI / 180f);
    }

    private static void AssertGaps(IEnumerable<LeviathanEvent> events, double floor)
    {
        double last = double.NegativeInfinity;
        foreach (var item in events)
        {
            Assert.IsTrue(item.SimulationTimeSeconds - last >= floor - 1e-5d,
                $"{item.Kind} at {item.SimulationTimeSeconds} followed {last} with a floor of {floor}.");
            last = item.SimulationTimeSeconds;
        }
    }

    private static LeviathanAgentView[] Replay(Rig rig)
    {
        var poses = new LeviathanAgentView[320];
        rig.Tick(0f, progression: Progression(true));
        for (int i = 0; i < poses.Length; i++)
        {
            rig.Tick(0.25f);
            poses[i] = rig.View();
        }
        return poses;
    }

    private static LeviathanProgressionInput Progression(bool lit) => new(lit, 0, false, false, 0f, 0f);

    private static LeviathanStepInput BaseInput(LeviathanProgressionInput progression) =>
        new(0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, false, 0f, 0f, false, 0f, 0f, 1f, 0f, false, progression);

    private sealed class Rig
    {
        private LeviathanProgressionInput _progression;
        private readonly LeviathanAgentView[] _views = new LeviathanAgentView[LeviathanSettings.HardBeastLimit];
        public LeviathanSimulation Simulation { get; }
        public Sea World { get; } = new();
        public List<LeviathanEvent> History { get; } = new();
        public LeviathanEvent[] EventBuffer { get; } = new LeviathanEvent[LeviathanSimulation.MaxEventsPerStep];

        public Rig(bool lit = true, bool freeRoam = false, ulong seed = LeviathanSimulation.DefaultSeed)
        {
            Simulation = new(seed);
            Tick(0f, progression: Progression(lit) with { IsFreeRoam = freeRoam });
        }

        public void Tick(float delta, float? environment = null, LeviathanProgressionInput? progression = null,
            bool calm = false, bool light = false, float beamX = 1f, float? irradiance = null, float boatX = 0f,
            float engineNoise = 0f, LeviathanSearchlightBeam? beam = null)
        {
            _progression = progression ?? _progression;
            var input = BaseInput(_progression) with
            {
                DeltaSeconds = delta, EnvDeltaSeconds = environment ?? delta, BoatChartX = boatX, DeadCalm = calm,
                SearchlightPowered = light, SearchlightDirX = beamX, SearchlightIrradiance01 = irradiance, EngineNoise01 = engineNoise,
                SearchlightBeam = beam,
            };
            Simulation.Step(input, World, EventBuffer, out int count);
            for (int i = 0; i < count; i++) History.Add(EventBuffer[i]);
        }

        public bool TryForce(LeviathanActionKind kind, out ulong id, float x = 90f, float dx = -1f, float dz = 0f) =>
            Simulation.TryForceAction(kind, x, 0f, dx, dz, 0f, 0f, out id);

        public void Force(LeviathanActionKind kind, float x = 90f, float dx = -1f, float dz = 0f)
        {
            Assert.IsTrue(TryForce(kind, out ulong id, x, dx, dz), $"Force {kind}");
            Assert.IsTrue(id > 0ul);
        }

        public LeviathanAgentView View()
        {
            Assert.IsTrue(Simulation.CopyViews(_views) > 0);
            return _views[0];
        }

        public int Count(LeviathanEventKind kind) => History.Count(item => item.Kind == kind);

        public LeviathanEvent SingleEvent(LeviathanEventKind kind)
        {
            Assert.AreEqual(1, Count(kind), $"Expected one {kind}.");
            return History.Single(item => item.Kind == kind);
        }
    }

    private sealed class Sea : ILeviathanWorldQuery
    {
        public const float ShallowMaxX = 57f;
        public int SiteQueries { get; private set; }
        public float DepthMeters { get; set; } = 120f;
        public float SurfaceLevel { get; set; }
        public bool ShallowStripEnabled { get; set; }
        public float BerthEdgeX { get; set; } = float.PositiveInfinity;

        public bool IsWaterSafe(float chartX, float chartZ, float minDepthMeters) => chartX < BerthEdgeX;

        public float SampleWaterDepth(float chartX, float chartZ) =>
            ShallowStripEnabled && chartX is >= 46f and <= ShallowMaxX ? 7f : DepthMeters;

        public float SampleMeanSurfaceLevel(float chartX, float chartZ) => SurfaceLevel;

        public bool TryPickDeepSite(float anchorX, float anchorZ, float minDist, float maxDist, float minDepth,
            float preferredBearingRad, out float outX, out float outZ)
        {
            SiteQueries++;
            float distance = (minDist + maxDist) * 0.5f;
            outX = anchorX + distance * MathF.Cos(preferredBearingRad);
            outZ = anchorZ + distance * MathF.Sin(preferredBearingRad);
            return true;
        }
    }
}
