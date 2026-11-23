namespace BuildZync.Domain.Modules.HandoverReviews;

public sealed record HandoverChange(
    DigitalHandover Package,
    HandoverEvent Event);
