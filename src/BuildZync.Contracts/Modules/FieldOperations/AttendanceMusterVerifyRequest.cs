namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>PM verifies present count for a muster date (no photo-purge invent).</summary>
public sealed record AttendanceMusterVerifyRequest(DateOnly Date);
