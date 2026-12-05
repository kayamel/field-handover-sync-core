namespace FieldHandover.Core;

public interface IHandoverEventStore
{
    bool TryAdd(HandoverEvent e);
    HandoverEvent? GetEvent(string eventId);
    EquipmentSnapshot? GetSnapshot(string equipmentId);
    void SaveSnapshot(EquipmentSnapshot snapshot);
}
