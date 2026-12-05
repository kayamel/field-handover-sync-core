using FieldHandover.Core;

namespace FieldHandover.Core.Tests;

public class HandoverReconcilerTests
{
    private const string Eq = "EQ-VHF-014";
    private const string Dev1 = "DEV-FIELD-01";
    private const string Dev2 = "DEV-FIELD-02";
    private const string Ali = "TECH-ALI";
    private const string Ayse = "TECH-AYSE";

    private static readonly DateTime T0 = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<string> Supervisors = ["SUP-01"];
    private readonly InMemoryHandoverStore _store = new();
    private readonly HandoverReconciler _r;

    public HandoverReconcilerTests() => _r = new(_store, Supervisors);

    private static HandoverEvent Ev(string id, string device, HandoverEventType t, int sec, string? recipient = null) =>
        new(id, Eq, device, "OP-07", recipient, t, T0.AddSeconds(sec));

    private static HandoverEvent By(string op, string id, HandoverEventType t, int sec, string? winner = null) =>
        new(id, Eq, "DEV-FIELD-03", op, null, t, T0.AddSeconds(sec), winner);

    private EquipmentSnapshot Snap => _store.GetSnapshot(Eq)!;

    private void Conflict() => _r.Reconcile([
        Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali),
        Ev("b", Dev2, HandoverEventType.CheckOut, 2, Ayse)]);

    [Fact]
    public void SecondConflictAfterResolutionAllowsSelectingCurrentHolder()
    {
        _r.Reconcile([
            Ev("a", Dev1, HandoverEventType.CheckOut, 1, "PERS-102"),
            Ev("b", Dev2, HandoverEventType.CheckOut, 2, "PERS-205")]);
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);

        _r.Reconcile([By("SUP-01", "r1", HandoverEventType.ConflictResolved, 3, "a")]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
        Assert.Equal("PERS-102", Snap.CurrentHolderId);

        _r.Reconcile([Ev("c", "DEV-FIELD-03", HandoverEventType.CheckOut, 4, "PERS-308")]);
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
        Assert.Equal("a", Snap.ActiveConflict!.PrimaryEvent.EventId);

        _r.Reconcile([By("SUP-01", "r2", HandoverEventType.ConflictResolved, 5, "a")]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
        Assert.Equal("PERS-102", Snap.CurrentHolderId);
        Assert.All(new[] { "a", "b", "c", "r1", "r2" }, id => Assert.NotNull(_store.GetEvent(id)));
    }

    [Fact]
    public void OutOfOrderBatchIsSortedByTime()
    {
        _r.Reconcile([Ev("b", Dev1, HandoverEventType.Return, 2), Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali)]);
        Assert.Equal(EquipmentState.Available, Snap.State);
    }

    [Fact]
    public void DuplicateEventIsSkipped()
    {
        var co = Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali);
        _r.Reconcile([co, co]);
        _r.Reconcile([co]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
    }

    [Fact]
    public void SecondDeviceCheckOutCreatesConflictAndLaterEventsAreAppended()
    {
        Conflict();
        _r.Reconcile([Ev("c", Dev1, HandoverEventType.Return, 3)]);

        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
        Assert.Equal("a", Snap.ActiveConflict!.PrimaryEvent.EventId);
        Assert.Equal(["b", "c"], Snap.ActiveConflict.ConflictingEvents.Select(x => x.EventId));
    }

    [Fact]
    public void ResolveWithWinnerCheckedOut_CancelAvailable()
    {
        Conflict();
        _r.Reconcile([By("SUP-01", "x", HandoverEventType.ConflictResolved, 3, "b")]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
        Assert.Equal(Ayse, Snap.CurrentHolderId);
        Assert.Null(Snap.ActiveConflict);

        var store2 = new InMemoryHandoverStore();
        var r2 = new HandoverReconciler(store2, Supervisors);
        r2.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali), Ev("b", Dev2, HandoverEventType.CheckOut, 2, Ayse),
            By("SUP-01", "x", HandoverEventType.ConflictResolved, 3)]);
        Assert.Equal(EquipmentState.Available, store2.GetSnapshot(Eq)!.State);
    }

    [Fact]
    public void MaintenanceRoundTripFromAvailable()
    {
        _r.Reconcile([By("SUP-01", "m1", HandoverEventType.SendToMaintenance, 1)]);
        Assert.Equal(EquipmentState.Maintenance, Snap.State);
        _r.Reconcile([By("SUP-01", "m2", HandoverEventType.ReturnFromMaintenance, 2)]);
        Assert.Equal(EquipmentState.Available, Snap.State);
    }

    [Fact]
    public void MaintenanceRejectedWhileCheckedOutOrConflicting()
    {
        _r.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali)]);
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([By("SUP-01", "m1", HandoverEventType.SendToMaintenance, 2)]));
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);

        _r.Reconcile([Ev("b", Dev2, HandoverEventType.CheckOut, 3, Ayse)]);
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([By("SUP-01", "m2", HandoverEventType.SendToMaintenance, 4)]));
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
    }

    [Fact]
    public void ReturnFromMaintenanceRejectedOutsideMaintenance()
    {
        _r.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali)]);
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([By("SUP-01", "m1", HandoverEventType.ReturnFromMaintenance, 2)]));
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);

        _r.Reconcile([Ev("b", Dev2, HandoverEventType.CheckOut, 3, Ayse)]);
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([By("SUP-01", "m2", HandoverEventType.ReturnFromMaintenance, 4)]));
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
    }

    [Fact]
    public void MaintenanceRejectsCheckOutAndReturn()
    {
        _r.Reconcile([By("SUP-01", "m1", HandoverEventType.SendToMaintenance, 1)]);
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 2, Ali)]));
        Assert.Throws<HandoverDomainException>(() => _r.Reconcile([Ev("b", Dev1, HandoverEventType.Return, 3)]));
        Assert.Equal(EquipmentState.Maintenance, Snap.State);
    }

    [Fact]
    public void UnauthorizedResolutionThrowsAndConflictStaysOpen()
    {
        Conflict();
        Assert.Throws<UnauthorizedResolutionException>(() =>
            _r.Reconcile([By("OP-07", "x", HandoverEventType.ConflictResolved, 3, "b")]));
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
        Assert.NotNull(Snap.ActiveConflict);

        _r.Reconcile([By("SUP-01", "x2", HandoverEventType.ConflictResolved, 4, "b")]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
    }

    [Fact]
    public void SameDeviceSameRecipientIsIgnored()
    {
        _r.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali), Ev("b", Dev1, HandoverEventType.CheckOut, 2, Ali)]);
        Assert.Equal(EquipmentState.CheckedOut, Snap.State);
        Assert.Equal("a", Snap.LastEventId);
    }

    [Fact]
    public void SameDeviceDifferentRecipientConflicts()
    {
        _r.Reconcile([Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali), Ev("b", Dev1, HandoverEventType.CheckOut, 2, Ayse)]);
        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
    }

    [Fact]
    public void ParallelSyncIsConsistent()
    {
        var co = Ev("a", Dev1, HandoverEventType.CheckOut, 1, Ali);
        var rival = Ev("b", Dev2, HandoverEventType.CheckOut, 2, Ayse);
        Parallel.For(0, 200, i => _r.Reconcile(i % 2 == 0 ? [co, rival] : [rival, co]));

        Assert.Equal(EquipmentState.ConflictPending, Snap.State);
        Assert.Single(Snap.ActiveConflict!.ConflictingEvents);

        Parallel.For(0, 100, i => _r.Reconcile([new($"e{i}", $"EQ-GEN-{i:000}", Dev1, "OP-07", Ali, HandoverEventType.CheckOut, T0)]));
        Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(EquipmentState.CheckedOut, _store.GetSnapshot($"EQ-GEN-{i:000}")!.State));
    }
}
