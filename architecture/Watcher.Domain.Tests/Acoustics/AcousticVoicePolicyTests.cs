using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Watcher.Domain.Acoustics;

namespace Watcher.Domain.Tests.Acoustics;

[TestClass]
public sealed class AcousticVoicePolicyTests
{
    [TestMethod]
    public void QuietFocusReclaimsBorrowedCapacityButWorldCannotTakeItBack()
    {
        Span<AcousticVoiceScore> active = stackalloc AcousticVoiceScore[AcousticVoicePolicy.Capacity];
        active[..8].Fill(new(AcousticVoiceClass.Bed, -60, 0));
        for (int i = 8; i < active.Length; i++) active[i] = new(AcousticVoiceClass.World, -6, i);
        for (int i = 0; i < 8; i++)
        {
            AcousticVoiceScore cue = new(AcousticVoiceClass.Focus, -40, active.Length + i);
            int slot = AcousticVoicePolicy.Admit(active, cue);
            Assert.AreEqual(active.Length - 1 - i, slot);
            active[slot] = cue;
        }

        int replacement = AcousticVoicePolicy.Admit(active, new(AcousticVoiceClass.World, 10, 41));
        Assert.AreEqual(AcousticVoiceClass.World, active[replacement].Class);
        Assert.AreEqual(-1, AcousticVoicePolicy.Admit(active, new(AcousticVoiceClass.World, -6, 42)));
    }

    [TestMethod]
    public void GreaterLoudnessCanReplaceOtherBorrowersWhenTheReservationIsFilled()
    {
        Span<AcousticVoiceScore> active = stackalloc AcousticVoiceScore[AcousticVoicePolicy.Capacity];
        active[..10].Fill(new(AcousticVoiceClass.Bed, -30, 0));
        active[10..26].Fill(new(AcousticVoiceClass.World, -20, 1));
        active[26..].Fill(new(AcousticVoiceClass.Focus, -70, 2));

        Assert.AreEqual(0, AcousticVoicePolicy.Admit(active, new(AcousticVoiceClass.World, -25, 3)));
        Assert.AreEqual(-1, AcousticVoicePolicy.Admit(active, new(AcousticVoiceClass.World, -35, 3)));
    }

    [TestMethod]
    public void Repeated120EmitterAdmissionIsDeterministicAndAllocatesNoManagedBytes()
    {
        Span<AcousticVoiceScore> first = stackalloc AcousticVoiceScore[AcousticVoicePolicy.Capacity];
        Span<AcousticVoiceScore> replay = stackalloc AcousticVoiceScore[AcousticVoicePolicy.Capacity];
        Assert.AreEqual(AcousticVoicePolicy.Capacity, RunEmitterSweep(first));

        long before = GC.GetAllocatedBytesForCurrentThread();
        int count = 0;
        for (int run = 0; run < 50; run++) count = RunEmitterSweep(replay);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.AreEqual(0L, allocated);
        Assert.AreEqual(AcousticVoicePolicy.Capacity, count);
        Assert.IsTrue(first.SequenceEqual(replay));
    }

    private static int RunEmitterSweep(Span<AcousticVoiceScore> active)
    {
        int count = 0;
        for (int i = 0; i < 120; i++)
        {
            var voice = new AcousticVoiceScore((AcousticVoiceClass)(i % 3), -i * 7 % 40, i);
            int slot = AcousticVoicePolicy.Admit(active[..count], voice);
            if (slot < 0) continue;
            active[slot] = voice;
            if (slot == count) count++;
        }
        return count;
    }

    [TestMethod]
    public void IncorrectVoiceClassOrLoudnessFailsBeforeChangingCapacity()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new AcousticVoiceScore((AcousticVoiceClass)3, 0, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new AcousticVoiceScore(AcousticVoiceClass.Bed, float.NaN, 0));
        Assert.AreEqual(0, AcousticVoicePolicy.Admit(ReadOnlySpan<AcousticVoiceScore>.Empty,
            new(AcousticVoiceClass.Bed, float.NegativeInfinity, 0)));
    }
}
