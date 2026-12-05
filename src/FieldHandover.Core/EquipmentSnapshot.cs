namespace FieldHandover.Core;

public record EquipmentSnapshot(
    string EquipmentId,
    EquipmentState State,
    string? CurrentHolderId,
    string? LastEventId,
    string? ActiveCheckoutEventId,
    ConflictCase? ActiveConflict,
    DateTime UpdatedAtUtc);
