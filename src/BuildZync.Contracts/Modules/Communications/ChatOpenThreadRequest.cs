namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Open a project chat thread (M6-16). Kind controls visibility.</summary>
public sealed record ChatOpenThreadRequest(string ThreadKind);
