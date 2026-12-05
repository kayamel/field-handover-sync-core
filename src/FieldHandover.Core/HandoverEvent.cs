namespace FieldHandover.Core;

public record HandoverEvent(
    string EventId,
    string EquipmentId,
    string DeviceId,
    string OperatorId,
    string? RecipientId,
    HandoverEventType Type,
    DateTime OccurredAtUtc,
    string? WinningEventId = null);
