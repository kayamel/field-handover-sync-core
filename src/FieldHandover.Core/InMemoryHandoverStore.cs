namespace FieldHandover.Core;

public class InMemoryHandoverStore : IHandoverEventStore
{
    private readonly Dictionary<string, HandoverEvent> _events = new();
    private readonly Dictionary<string, EquipmentSnapshot> _snapshots = new();

    public bool TryAdd(HandoverEvent e) => _events.TryAdd(e.EventId, e);

    public HandoverEvent? GetEvent(string eventId) => _events.GetValueOrDefault(eventId);

    public EquipmentSnapshot? GetSnapshot(string equipmentId) => _snapshots.GetValueOrDefault(equipmentId);

    public void SaveSnapshot(EquipmentSnapshot snapshot) => _snapshots[snapshot.EquipmentId] = snapshot;
}
