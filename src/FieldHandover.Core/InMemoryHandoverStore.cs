namespace FieldHandover.Core;

// Reconciler aynı nesne üzerinde lock alır; Monitor reentrant olduğu için tek bir kilit hem tekil işlemleri hem uzlaştırmayı korur.
public class InMemoryHandoverStore : IHandoverEventStore
{
    private readonly Dictionary<string, HandoverEvent> _events = new();
    private readonly Dictionary<string, EquipmentSnapshot> _snapshots = new();

    public bool TryAdd(HandoverEvent e) { lock (this) return _events.TryAdd(e.EventId, e); }

    public HandoverEvent? GetEvent(string eventId) { lock (this) return _events.GetValueOrDefault(eventId); }

    public EquipmentSnapshot? GetSnapshot(string equipmentId) { lock (this) return _snapshots.GetValueOrDefault(equipmentId); }

    public void SaveSnapshot(EquipmentSnapshot snapshot) { lock (this) _snapshots[snapshot.EquipmentId] = snapshot; }
}
