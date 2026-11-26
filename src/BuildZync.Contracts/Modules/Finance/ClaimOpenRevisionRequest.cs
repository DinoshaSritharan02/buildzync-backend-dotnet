namespace BuildZync.Contracts.Modules.Finance;

/// <summary>PM opens a new claim draft version after Owner rejection (M6-08). Prior claim stays immutable.</summary>
public sealed record ClaimOpenRevisionRequest(string NewClaimNumber);
