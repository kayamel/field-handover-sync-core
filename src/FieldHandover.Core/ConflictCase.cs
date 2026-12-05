namespace FieldHandover.Core;

public record ConflictCase(
    string EquipmentId,
    HandoverEvent PrimaryEvent,
    IReadOnlyList<HandoverEvent> ConflictingEvents,
    DateTime DetectedAtUtc);
