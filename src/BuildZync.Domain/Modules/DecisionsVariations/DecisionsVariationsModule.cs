namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>
/// Owner decisions and exact-version variations with once-only baseline apply (M6).
/// M6-12: <see cref="VariationService"/> — draft → PM proposal → exact-version Owner decision → once-only baseline.
/// </summary>
public static class DecisionsVariationsModule
{
    public const string Name = "DecisionsVariations";
    public const string OwnerDeveloper = "Dev2";
}
