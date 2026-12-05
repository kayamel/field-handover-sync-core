using FieldHandover.Core;

namespace FieldHandover.Core.Tests;

public class HandoverReconcilerTests
{
    private static readonly DateTime T0 = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly InMemoryHandoverStore _store = new();
    private readonly HandoverReconciler _r;

    public HandoverReconcilerTests() => _r = new(_store);

    private static HandoverEvent Ev(string id, string device, HandoverEventType t, int sec, string? recipient = null, string? winner = null) =>
        new(id, "EQ1", device, "op", recipient, t, T0.AddSeconds(sec), winner);

    [Fact]
    public void OutOfOrderBatchIsSortedByTime()
    {
        _r.Reconcile([Ev("b", "d1", HandoverEventType.Return, 2), Ev("a", "d1", HandoverEventType.CheckOut, 1, "r1")]);
        Assert.Equal(EquipmentState.Available, _store.GetSnapshot("EQ1")!.State);
    }

    [Fact]
    public void DuplicateEventIsSkipped()
    {
        var co = Ev("a", "d1", HandoverEventType.CheckOut, 1, "r1");
        _r.Reconcile([co, co]);
        _r.Reconcile([co]);
        Assert.Equal(EquipmentState.CheckedOut, _store.GetSnapshot("EQ1")!.State);
    }

    [Fact]
    public void SecondDeviceCheckOutCreatesConflictAndLaterEventsAreAppended()
    {
        _r.Reconcile([
            Ev("a", "d1", HandoverEventType.CheckOut, 1, "r1"),
            Ev("b", "d2", HandoverEventType.CheckOut, 2, "r2"),
            Ev("c", "d1", HandoverEventType.Return, 3)]);

        var s = _store.GetSnapshot("EQ1")!;
        Assert.Equal(EquipmentState.ConflictPending, s.State);
        Assert.Equal("a", s.ActiveConflict!.PrimaryEvent.EventId);
        Assert.Equal(["b", "c"], s.ActiveConflict.ConflictingEvents.Select(x => x.EventId));
    }

    [Fact]
    public void ResolveWithWinnerCheckedOut_CancelAvailable()
    {
        _r.Reconcile([Ev("a", "d1", HandoverEventType.CheckOut, 1, "r1"), Ev("b", "d2", HandoverEventType.CheckOut, 2, "r2"),
            Ev("x", "d3", HandoverEventType.ConflictResolved, 3, winner: "b")]);
        var s = _store.GetSnapshot("EQ1")!;
        Assert.Equal(EquipmentState.CheckedOut, s.State);
        Assert.Equal("r2", s.CurrentHolderId);
        Assert.Null(s.ActiveConflict);

        var store2 = new InMemoryHandoverStore();
        new HandoverReconciler(store2).Reconcile([Ev("a", "d1", HandoverEventType.CheckOut, 1, "r1"), Ev("b", "d2", HandoverEventType.CheckOut, 2, "r2"),
            Ev("x", "d3", HandoverEventType.ConflictResolved, 3)]);
        Assert.Equal(EquipmentState.Available, store2.GetSnapshot("EQ1")!.State);
    }
}
