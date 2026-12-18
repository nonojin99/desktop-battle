using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class BehaviorArbiterTests
{
    [Fact]
    public void TryAcquire_HigherPriorityPreemptsLower_AndDisposeRestoresLower()
    {
        double now = 10.0;
        var arbiter = new BehaviorArbiter(() => now);
        var events = new List<(string? Owner, BehaviorPriority? Priority)>();
        arbiter.ActiveLeaseChanged += (owner, prio) => events.Add((owner, prio));

        IDisposable? idleLease = arbiter.TryAcquire("idle", BehaviorPriority.IdleWander);
        Assert.NotNull(idleLease);
        Assert.Equal("idle", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.IdleWander, arbiter.CurrentPriority);

        // Higher priority preempts idle.
        IDisposable? dragLease = arbiter.TryAcquire("drag", BehaviorPriority.UserDrag);
        Assert.NotNull(dragLease);
        Assert.Equal("drag", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.UserDrag, arbiter.CurrentPriority);

        // Lower priority cannot preempt active UserDrag.
        IDisposable? ambientLease = arbiter.TryAcquire("ambient", BehaviorPriority.Ambient);
        Assert.Null(ambientLease);
        Assert.Equal("drag", arbiter.CurrentOwnerId);

        // Even higher priority (PresenterBriefing) preempts UserDrag.
        IDisposable? presenterLease = arbiter.TryAcquire("presenter", BehaviorPriority.PresenterBriefing);
        Assert.NotNull(presenterLease);
        Assert.Equal("presenter", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.PresenterBriefing, arbiter.CurrentPriority);

        // Disposing presenter restores drag.
        presenterLease.Dispose();
        Assert.Equal("drag", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.UserDrag, arbiter.CurrentPriority);

        // Disposing drag restores idle.
        dragLease.Dispose();
        Assert.Equal("idle", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.IdleWander, arbiter.CurrentPriority);

        // Disposing idle clears active lease.
        idleLease.Dispose();
        Assert.Null(arbiter.CurrentOwnerId);
        Assert.Null(arbiter.CurrentPriority);
        Assert.False(arbiter.HasActiveLease);

        Assert.True(events.Count >= 5);
    }

    [Fact]
    public void TryAcquire_TtlExpiry_AutomaticallyRestoresUnderlyingLease()
    {
        double now = 100.0;
        var arbiter = new BehaviorArbiter(() => now);

        using IDisposable? baseLease = arbiter.TryAcquire("idle", BehaviorPriority.IdleWander);
        Assert.NotNull(baseLease);

        using IDisposable? speechLease = arbiter.TryAcquire("assistant", BehaviorPriority.AssistantSpeech, TimeSpan.FromSeconds(5.0));
        Assert.NotNull(speechLease);
        Assert.Equal("assistant", arbiter.CurrentOwnerId);

        // Still active at t = 104.9s.
        now = 104.9;
        arbiter.PruneExpired(now);
        Assert.Equal("assistant", arbiter.CurrentOwnerId);

        // Expired at t = 105.0s -> underlying idle lease restored.
        now = 105.0;
        arbiter.PruneExpired(now);
        Assert.Equal("idle", arbiter.CurrentOwnerId);
        Assert.Equal(BehaviorPriority.IdleWander, arbiter.CurrentPriority);
    }
}
