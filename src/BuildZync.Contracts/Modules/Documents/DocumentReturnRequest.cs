namespace BuildZync.Contracts.Modules.Documents;

/// <summary>PM returns an internal revision to draft (reason required; no ObjectKey leak).</summary>
public sealed record DocumentReturnRequest(string ReturnReason);
