namespace FieldHandover.Core;

public record EquipmentSnapshot(
    string EquipmentId,
    EquipmentState State,
    string? CurrentHolderId,
    string? LastEventId,
    ConflictCase? ActiveConflict,
    DateTime UpdatedAtUtc);
