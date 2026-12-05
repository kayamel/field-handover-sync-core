namespace FieldHandover.Core;

public class HandoverDomainException(string message) : Exception(message);

public class UnauthorizedResolutionException(string message) : HandoverDomainException(message);

public class HandoverReconciler(IHandoverEventStore store, IReadOnlySet<string> authorizedResolverIds)
{
    public void Reconcile(IEnumerable<HandoverEvent> batch)
    {
        var ordered = batch.OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.EventId, StringComparer.Ordinal).ToList();

        lock (store)
        {
            foreach (var e in ordered)
            {
                if (store.GetEvent(e.EventId) is not null) continue;
                Apply(e);
                // Reddedilen olay (istisna) kaydedilmez; düzeltilip yeniden gönderilebilir.
                store.TryAdd(e);
            }
        }
    }

    private void Apply(HandoverEvent e)
    {
        var snap = store.GetSnapshot(e.EquipmentId)
            ?? new EquipmentSnapshot(e.EquipmentId, EquipmentState.Available, null, null, null, null, e.OccurredAtUtc);

        var next = (snap.State, e.Type) switch
        {
            (EquipmentState.Available, HandoverEventType.CheckOut) =>
                snap with { State = EquipmentState.CheckedOut, CurrentHolderId = e.RecipientId, ActiveCheckoutEventId = e.EventId },

            (EquipmentState.CheckedOut, HandoverEventType.Return) =>
                snap with { State = EquipmentState.Available, CurrentHolderId = null, ActiveCheckoutEventId = null },

            (EquipmentState.CheckedOut, HandoverEventType.CheckOut) => CheckOutWhileCheckedOut(snap, e),

            (EquipmentState.ConflictPending, HandoverEventType.CheckOut or HandoverEventType.Return) =>
                snap with { ActiveConflict = snap.ActiveConflict! with { ConflictingEvents = [.. snap.ActiveConflict.ConflictingEvents, e] } },

            (EquipmentState.ConflictPending, HandoverEventType.ConflictResolved) => Resolve(snap, e),

            (EquipmentState.Available, HandoverEventType.SendToMaintenance) =>
                snap with { State = EquipmentState.Maintenance },

            (EquipmentState.CheckedOut or EquipmentState.ConflictPending, HandoverEventType.SendToMaintenance) =>
                throw new HandoverDomainException($"{e.EquipmentId} {snap.State} durumunda bakıma alınamaz."),

            (EquipmentState.Maintenance, HandoverEventType.ReturnFromMaintenance) =>
                snap with { State = EquipmentState.Available },

            (_, HandoverEventType.ReturnFromMaintenance) =>
                throw new HandoverDomainException($"{e.EquipmentId} {snap.State} durumunda bakımdan dönüş kabul edilmez."),

            (EquipmentState.Maintenance, HandoverEventType.CheckOut or HandoverEventType.Return) =>
                throw new HandoverDomainException($"{e.EquipmentId} bakımda; {e.Type} kabul edilmez."),

            _ => null,
        };

        if (next is null) return;
        store.SaveSnapshot(next with { LastEventId = e.EventId, UpdatedAtUtc = e.OccurredAtUtc });
    }

    // Aynı cihaz + aynı alıcı: çift barkod okutma, yok sayılır. Diğer her durum zimmet çakışmasıdır.
    private EquipmentSnapshot? CheckOutWhileCheckedOut(EquipmentSnapshot snap, HandoverEvent e)
    {
        var primary = store.GetEvent(snap.ActiveCheckoutEventId!)!;
        if (primary.DeviceId == e.DeviceId && primary.RecipientId == e.RecipientId) return null;

        return snap with
        {
            State = EquipmentState.ConflictPending,
            CurrentHolderId = null,
            ActiveConflict = new ConflictCase(e.EquipmentId, primary, [e], e.OccurredAtUtc),
        };
    }

    private EquipmentSnapshot? Resolve(EquipmentSnapshot snap, HandoverEvent e)
    {
        if (!authorizedResolverIds.Contains(e.OperatorId))
            throw new UnauthorizedResolutionException($"{e.OperatorId} çakışmayı çözmeye yetkili değil.");

        if (e.WinningEventId is null)
            return snap with { State = EquipmentState.Available, CurrentHolderId = null, ActiveCheckoutEventId = null, ActiveConflict = null };

        var c = snap.ActiveConflict!;
        var winner = c.ConflictingEvents.Prepend(c.PrimaryEvent)
            .FirstOrDefault(x => x.EventId == e.WinningEventId && x.Type == HandoverEventType.CheckOut);

        return winner is null
            ? null
            : snap with { State = EquipmentState.CheckedOut, CurrentHolderId = winner.RecipientId, ActiveCheckoutEventId = winner.EventId, ActiveConflict = null };
    }
}
