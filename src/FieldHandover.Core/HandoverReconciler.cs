namespace FieldHandover.Core;

public class HandoverReconciler(IHandoverEventStore store)
{
    public void Reconcile(IEnumerable<HandoverEvent> batch)
    {
        foreach (var e in batch.OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.EventId, StringComparer.Ordinal))
        {
            if (!store.TryAdd(e)) continue;
            Apply(e);
        }
    }

    private void Apply(HandoverEvent e)
    {
        var snap = store.GetSnapshot(e.EquipmentId)
            ?? new EquipmentSnapshot(e.EquipmentId, EquipmentState.Available, null, null, null, e.OccurredAtUtc);

        var next = (snap.State, e.Type) switch
        {
            (EquipmentState.Available, HandoverEventType.CheckOut) =>
                snap with { State = EquipmentState.CheckedOut, CurrentHolderId = e.RecipientId },

            (EquipmentState.CheckedOut, HandoverEventType.Return) =>
                snap with { State = EquipmentState.Available, CurrentHolderId = null },

            // Aynı cihazdan tekrar CheckOut çakışma değil, yok sayılır.
            (EquipmentState.CheckedOut, HandoverEventType.CheckOut) when store.GetEvent(snap.LastEventId!)!.DeviceId != e.DeviceId =>
                snap with
                {
                    State = EquipmentState.ConflictPending,
                    CurrentHolderId = null,
                    ActiveConflict = new ConflictCase(e.EquipmentId, store.GetEvent(snap.LastEventId!)!, [e], e.OccurredAtUtc),
                },

            (EquipmentState.ConflictPending, HandoverEventType.CheckOut or HandoverEventType.Return) =>
                snap with { ActiveConflict = snap.ActiveConflict! with { ConflictingEvents = [.. snap.ActiveConflict.ConflictingEvents, e] } },

            (EquipmentState.ConflictPending, HandoverEventType.ConflictResolved) => Resolve(snap, e),

            _ => null,
        };

        if (next is null) return;
        store.SaveSnapshot(next with { LastEventId = e.EventId, UpdatedAtUtc = e.OccurredAtUtc });
    }

    // Yetkili operatör doğrulaması kapsam dışı: ConflictResolved olayını gönderen operatöre güvenilir.
    private static EquipmentSnapshot? Resolve(EquipmentSnapshot snap, HandoverEvent e)
    {
        if (e.WinningEventId is null)
            return snap with { State = EquipmentState.Available, CurrentHolderId = null, ActiveConflict = null };

        var c = snap.ActiveConflict!;
        var winner = c.ConflictingEvents.Prepend(c.PrimaryEvent)
            .FirstOrDefault(x => x.EventId == e.WinningEventId && x.Type == HandoverEventType.CheckOut);

        return winner is null
            ? null
            : snap with { State = EquipmentState.CheckedOut, CurrentHolderId = winner.RecipientId, ActiveConflict = null };
    }
}
