English | [Türkçe](README.tr.md)

# FieldHandover.Core

Offline-first equipment handover reconciliation library for .NET 10.

## Problem & Design Rationale

Field devices record check-outs and returns while disconnected and sync later. Two devices can therefore record a check-out of the same equipment before either sees the other's event.

With Last-Write-Wins (LWW), the event with the latest timestamp overwrites the state. The earlier holder is silently erased: the system reports one holder while two people believe they hold the equipment, and nothing marks the discrepancy. Device clock skew makes the "last" write arbitrary, so the outcome is also not reproducible.

This library avoids overwriting:

- Every event is kept in an append-only log keyed by `EventId`. Nothing is edited or deleted.
- A second check-out that contradicts the current holder does not replace it. The equipment moves to `ConflictPending` and the competing events are stored in a `ConflictCase`.
- While `ConflictPending`, further check-outs and returns are appended to the case and do not change state.
- An authorized operator resolves the case explicitly, either selecting the winning check-out or cancelling.

The decision about who holds the equipment is made by a person, not by timestamp order.

## State Machine

States: `Available`, `CheckedOut`, `ConflictPending`, `Maintenance`. A new equipment record starts as `Available`.

| Current state | Event | Result |
|---|---|---|
| Available | CheckOut | CheckedOut (holder = RecipientId) |
| Available | SendToMaintenance | Maintenance |
| Available | Return, ConflictResolved | Ignored |
| Available | ReturnFromMaintenance | `HandoverDomainException` |
| CheckedOut | Return | Available |
| CheckedOut | CheckOut, same device and same RecipientId | Ignored |
| CheckedOut | CheckOut, different device or different RecipientId | ConflictPending |
| CheckedOut | SendToMaintenance | `HandoverDomainException` |
| CheckedOut | ReturnFromMaintenance | `HandoverDomainException` |
| ConflictPending | CheckOut, Return | Appended to conflict list, state unchanged |
| ConflictPending | ConflictResolved with WinningEventId | CheckedOut (holder = winner's RecipientId) |
| ConflictPending | ConflictResolved without WinningEventId | Available |
| ConflictPending | SendToMaintenance, ReturnFromMaintenance | `HandoverDomainException` |
| Maintenance | ReturnFromMaintenance | Available |
| Maintenance | CheckOut, Return | `HandoverDomainException` |
| Maintenance | SendToMaintenance | Ignored |

Any combination not listed is ignored without changing state. A `ConflictResolved` event whose `WinningEventId` does not refer to a `CheckOut` in the active case is ignored and the conflict stays open.

## Reconciliation & Conflict Rules

- Idempotency: an event whose `EventId` is already in the store is skipped. Re-sending a batch has no effect.
- Ordering: each batch is sorted by `OccurredAtUtc`, with `EventId` (ordinal) as the tie-breaker, before being applied.
- Rejected events: an event that throws is not stored, so it can be corrected and re-sent. Events of the same batch applied before the exception remain applied; later ones are not processed.
- Same device, same recipient: a repeated check-out from the same `DeviceId` with the same `RecipientId` is treated as a double barcode scan and ignored.
- Same device, different recipient: a check-out from the same `DeviceId` for a different `RecipientId` is a conflicting assignment and moves the equipment to `ConflictPending`.
- Different device: a check-out from another `DeviceId` always conflicts while the equipment is `CheckedOut`.
- Resolution: a `ConflictResolved` event is accepted only if `OperatorId` is in the set of authorized IDs passed to `HandoverReconciler`. Otherwise `UnauthorizedResolutionException` is thrown and the conflict remains open.
- Concurrency: the store and `Reconcile` lock on the store instance, so a batch is applied atomically with respect to other threads.

## Running Tests

```
dotnet test
```
