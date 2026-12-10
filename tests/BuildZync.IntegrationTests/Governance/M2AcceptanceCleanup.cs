using System.Text.RegularExpressions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Tracks one acceptance run and builds the only delete statements the fixture may execute.
/// Statements are parameterized, limited to this run's namespace, and never drop a database.
/// This class does not open a connection. Cleanup has not been executed against PostgreSQL.
/// </summary>
internal static class M2AcceptanceCleanup
{
    public const string TokenPattern = "^m2pg[0-9a-f]{8}$";

    public static bool IsRunToken(string? token) =>
        token is not null && Regex.IsMatch(token, TokenPattern, RegexOptions.CultureInvariant);

    public static string EscapeLikePrefix(string prefix) =>
        prefix.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
        + "%";

    public static IReadOnlyList<M2CleanupStatement> Statements(M2AcceptanceLedger ledger)
    {
        if (!IsRunToken(ledger.RunToken))
        {
            throw new InvalidOperationException("M2 cleanup refused an invalid run token.");
        }

        var users = ledger.ScopedIds(ledger.UserIds, ledger.UserPrefix);
        var organisations = ledger.ScopedIds(ledger.OrganisationIds, ledger.OrganisationPrefix);
        var memberships = ledger.ScopedIds(ledger.MembershipIds, ledger.MembershipPrefix);
        if (users.Count == 0 && organisations.Count == 0 && memberships.Count == 0)
        {
            return [];
        }

        var userPrefix = EscapeLikePrefix(ledger.UserPrefix);
        var organisationPrefix = EscapeLikePrefix(ledger.OrganisationPrefix);
        var membershipPrefix = EscapeLikePrefix(ledger.MembershipPrefix);
        return
        [
            Statement(
                """
                UPDATE tender_invitations
                   SET submitted_quotation_id = NULL
                 WHERE org_id = ANY(@orgIds)
                   AND org_id LIKE @orgPrefix ESCAPE '\'
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix)),
            Statement(
                """
                UPDATE quotations
                   SET supersedes_quotation_id = NULL
                 WHERE org_id = ANY(@orgIds)
                   AND org_id LIKE @orgPrefix ESCAPE '\'
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix)),
            Statement(
                """
                DELETE FROM quotation_line_items
                 WHERE quotation_id IN (
                       SELECT id FROM quotations
                        WHERE org_id = ANY(@orgIds)
                          AND org_id LIKE @orgPrefix ESCAPE '\')
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix)),
            Statement(
                """
                DELETE FROM quotations
                 WHERE org_id = ANY(@orgIds)
                   AND org_id LIKE @orgPrefix ESCAPE '\'
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix)),
            Statement(
                """
                DELETE FROM tender_invitations
                 WHERE org_id = ANY(@orgIds)
                   AND org_id LIKE @orgPrefix ESCAPE '\'
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix)),
            Statement(
                """
                DELETE FROM tender_rounds
                 WHERE project_id IN (
                       SELECT id FROM projects
                        WHERE owner_user_id = ANY(@userIds)
                          AND owner_user_id LIKE @userPrefix ESCAPE '\')
                """,
                Ids("userIds", users),
                Text("userPrefix", userPrefix)),
            Statement(
                """
                DELETE FROM projects
                 WHERE owner_user_id = ANY(@userIds)
                   AND owner_user_id LIKE @userPrefix ESCAPE '\'
                """,
                Ids("userIds", users),
                Text("userPrefix", userPrefix)),
            Statement(
                """
                DELETE FROM organisation_memberships
                 WHERE id = ANY(@membershipIds)
                   AND id LIKE @membershipPrefix ESCAPE '\'
                   AND org_id = ANY(@orgIds)
                   AND org_id LIKE @orgPrefix ESCAPE '\'
                   AND user_id = ANY(@userIds)
                   AND user_id LIKE @userPrefix ESCAPE '\'
                """,
                Ids("membershipIds", memberships),
                Text("membershipPrefix", membershipPrefix),
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix),
                Ids("userIds", users),
                Text("userPrefix", userPrefix)),
            Statement(
                """
                DELETE FROM organisations
                 WHERE id = ANY(@orgIds)
                   AND id LIKE @orgPrefix ESCAPE '\'
                   AND business_reg_no = id
                   AND legal_name = @legalName
                """,
                Ids("orgIds", organisations),
                Text("orgPrefix", organisationPrefix),
                Text("legalName", ledger.Marker)),
            Statement(
                """
                DELETE FROM users
                 WHERE id = ANY(@userIds)
                   AND id LIKE @userPrefix ESCAPE '\'
                   AND full_name = @fullName
                   AND email = id || '@example.invalid'
                """,
                Ids("userIds", users),
                Text("userPrefix", userPrefix),
                Text("fullName", ledger.Marker))
        ];
    }

    public static string ManualRecoveryProcedure(string runToken)
    {
        if (!IsRunToken(runToken))
        {
            throw new InvalidOperationException(
                "M2 recovery requires the exact run token. It does not accept a database name.");
        }

        var marker = "M2 " + runToken;
        return
            $"""
            BuildZync M2 acceptance recovery for one interrupted run.
            Run this only on the authorized disposable database after a future approval.
            Do not drop the database.
            Do not run these statements against a shared or protected database.
            Set parameter run_token to {runToken}.
            Set parameter full_name and legal_name to {marker}.
            Bind user_like, org_like, and membership_like to the escaped prefixes of that token.
            A read-only lookup may list leftover runs. It is not a delete:

            SELECT id, full_name
              FROM users
             WHERE id LIKE 'usr\_m2pg%' ESCAPE '\'
               AND email = id || '@example.invalid'
               AND full_name LIKE 'M2 m2pg%';

            Then delete only the selected token, in this order:
            clear tender_invitations.submitted_quotation_id for organisations of the token;
            clear quotations.supersedes_quotation_id for those organisations;
            delete quotation_line_items of those quotations;
            delete quotations of those organisations;
            delete tender_invitations of those organisations;
            delete tender_rounds whose project owner is a user of the token;
            delete projects owned by those users;
            delete organisation_memberships of those users and organisations;
            delete organisations whose id, business_reg_no, and legal_name match the token;
            delete users whose id, full_name, and email match the token.
            Every delete keeps both the id list, when a manifest exists, and the token prefix.
            The manifest file is %TEMP%\\buildzync-m2-acceptance\\{runToken}.txt and contains no connection string.
            """;
    }

    private static M2CleanupStatement Statement(string commandText, params M2CleanupParameter[] parameters) =>
        new(commandText, parameters);

    private static M2CleanupParameter Ids(string name, IReadOnlyList<string> ids) =>
        new(name, ids.ToArray());

    private static M2CleanupParameter Text(string name, string value) =>
        new(name, value);
}

internal sealed record M2CleanupStatement(string CommandText, IReadOnlyList<M2CleanupParameter> Parameters);

internal sealed record M2CleanupParameter(string Name, object Value);

internal sealed class M2AcceptanceLedger
{
    private readonly object manifestGate = new();

    public M2AcceptanceLedger(string? runToken = null)
    {
        RunToken = runToken ?? "m2pg" + Guid.NewGuid().ToString("N")[..8];
        if (!M2AcceptanceCleanup.IsRunToken(RunToken))
        {
            throw new InvalidOperationException("M2 acceptance run token is invalid.");
        }
    }

    public string RunToken { get; }

    public string Marker => "M2 " + RunToken;

    public string UserPrefix => "usr_" + RunToken + "_";

    public string OrganisationPrefix => "org_" + RunToken + "_";

    public string MembershipPrefix => "mem_" + RunToken + "_";

    public List<string> UserIds { get; } = [];

    public List<string> OrganisationIds { get; } = [];

    public List<string> MembershipIds { get; } = [];

    public List<string> ProjectIds { get; } = [];

    public List<string> RoundIds { get; } = [];

    public List<string> InvitationIds { get; } = [];

    public List<string> QuotationIds { get; } = [];

    public string ManifestPath =>
        Path.Combine(Path.GetTempPath(), "buildzync-m2-acceptance", RunToken + ".txt");

    public void RegisterUser(string id) => RegisterNamespaced(UserIds, id, UserPrefix);

    public void RegisterOrganisation(string id) => RegisterNamespaced(OrganisationIds, id, OrganisationPrefix);

    public void RegisterMembership(string id) => RegisterNamespaced(MembershipIds, id, MembershipPrefix);

    public void RegisterProject(string id) => RegisterCanonical(ProjectIds, id, "prj_");

    public void RegisterRound(string id) => RegisterCanonical(RoundIds, id, "rnd_");

    public void RegisterInvitation(string id) => RegisterCanonical(InvitationIds, id, "tin_");

    public void RegisterQuotation(string id) => RegisterCanonical(QuotationIds, id, "qte_");

    public IReadOnlyList<string> ScopedIds(IReadOnlyList<string> ids, string prefix) =>
        ids.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToArray();

    public string ManifestText()
    {
        var recovery = M2AcceptanceCleanup.ManualRecoveryProcedure(RunToken);
        return
            $"""
            BuildZync M2 acceptance recovery manifest
            RunToken: {RunToken}
            Do not drop the database.
            This file is not a connection string.
            Users: {string.Join(",", UserIds)}
            Organisations: {string.Join(",", OrganisationIds)}
            Memberships: {string.Join(",", MembershipIds)}
            Projects: {string.Join(",", ProjectIds)}
            Rounds: {string.Join(",", RoundIds)}
            Invitations: {string.Join(",", InvitationIds)}
            Quotations: {string.Join(",", QuotationIds)}
            {recovery}
            """;
    }

    public void PublishManifest()
    {
        lock (manifestGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
            File.WriteAllText(ManifestPath, ManifestText());
        }
    }

    public void DeleteManifest()
    {
        lock (manifestGate)
        {
            if (File.Exists(ManifestPath))
            {
                File.Delete(ManifestPath);
            }
        }
    }

    private static void RegisterNamespaced(List<string> ids, string id, string prefix)
    {
        if (id.Length != prefix.Length + 32
            || !id.StartsWith(prefix, StringComparison.Ordinal)
            || !IsHex(id[prefix.Length..]))
        {
            throw new InvalidOperationException("M2 cleanup refused an id outside the run namespace.");
        }

        AddOnce(ids, id);
    }

    private static void RegisterCanonical(List<string> ids, string id, string prefix)
    {
        if (id.Length != prefix.Length + 32
            || !id.StartsWith(prefix, StringComparison.Ordinal)
            || !IsHex(id[prefix.Length..]))
        {
            throw new InvalidOperationException("M2 cleanup refused an id outside the generated tender namespace.");
        }

        AddOnce(ids, id);
    }

    private static void AddOnce(List<string> ids, string id)
    {
        if (!ids.Contains(id, StringComparer.Ordinal))
        {
            ids.Add(id);
        }
    }

    private static bool IsHex(string value) =>
        value.Length > 0 && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
