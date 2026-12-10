namespace BuildZync.IntegrationTests;

/// <summary>
/// Proves the acceptance cleanup builder stays inside one run namespace.
/// These tests never open a database connection.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M2AcceptanceCleanupGuardTests
{
    [Theory]
    [InlineData("buildzync_dev")]
    [InlineData("buildzync_model_check")]
    [InlineData("m2pg")]
    [InlineData("m2pg0123abc")]
    [InlineData("m2pg0123ABCD")]
    [InlineData("m2pg0123ab%")]
    public void Ledger_rejects_a_token_that_is_not_one_acceptance_run(string token)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new M2AcceptanceLedger(token));
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
        var recovery = Assert.Throws<InvalidOperationException>(() => M2AcceptanceCleanup.ManualRecoveryProcedure(token));
        Assert.DoesNotContain("DROP", recovery.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ledger_rejects_ids_outside_the_run_namespace()
    {
        var ledger = new M2AcceptanceLedger("m2pg0123abcd");
        Assert.Throws<InvalidOperationException>(() => ledger.RegisterUser("usr_m2pg_shared"));
        Assert.Throws<InvalidOperationException>(() => ledger.RegisterOrganisation("org_buildzync_dev"));
        Assert.Throws<InvalidOperationException>(() => ledger.RegisterProject("project-shared"));
        Assert.Throws<InvalidOperationException>(() => ledger.RegisterQuotation("qte_short"));
        Assert.Empty(ledger.UserIds);
        Assert.Empty(ledger.ProjectIds);
    }

    [Fact]
    public void Cleanup_statements_keep_the_run_prefix_and_never_drop_a_database()
    {
        var ledger = new M2AcceptanceLedger("m2pg0123abcd");
        var userId = ledger.UserPrefix + new string('a', 32);
        var orgId = ledger.OrganisationPrefix + new string('b', 32);
        var membershipId = ledger.MembershipPrefix + new string('c', 32);
        ledger.RegisterUser(userId);
        ledger.RegisterOrganisation(orgId);
        ledger.RegisterMembership(membershipId);
        ledger.UserIds.Add("usr_shared_person");
        ledger.OrganisationIds.Add("org_buildzync_dev");

        var statements = M2AcceptanceCleanup.Statements(ledger);
        var combined = string.Join("\n", statements.Select(statement => statement.CommandText));
        Assert.DoesNotContain("DROP", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ledger.RunToken, combined, StringComparison.Ordinal);
        Assert.Contains("ESCAPE", combined, StringComparison.Ordinal);
        Assert.Contains("owner_user_id LIKE @userPrefix", combined, StringComparison.Ordinal);
        Assert.Contains("org_id LIKE @orgPrefix", combined, StringComparison.Ordinal);
        Assert.Contains("business_reg_no = id", combined, StringComparison.Ordinal);
        Assert.Contains("email = id || '@example.invalid'", combined, StringComparison.Ordinal);

        var order = new[]
        {
            "UPDATE tender_invitations",
            "UPDATE quotations",
            "DELETE FROM quotation_line_items",
            "DELETE FROM quotations",
            "DELETE FROM tender_invitations",
            "DELETE FROM tender_rounds",
            "DELETE FROM projects",
            "DELETE FROM organisation_memberships",
            "DELETE FROM organisations",
            "DELETE FROM users"
        };
        var cursor = -1;
        foreach (var marker in order)
        {
            var next = combined.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(next > cursor, marker);
            cursor = next;
        }

        var userDelete = statements.Single(statement => statement.CommandText.Contains("DELETE FROM users", StringComparison.Ordinal));
        var userIds = (string[])userDelete.Parameters.Single(parameter => parameter.Name == "userIds").Value;
        Assert.Equal(new[] { userId }, userIds);
        Assert.DoesNotContain("usr_shared_person", userIds);

        var organisationDelete = statements.Single(statement => statement.CommandText.Contains("DELETE FROM organisations", StringComparison.Ordinal));
        var organisationIds = (string[])organisationDelete.Parameters.Single(parameter => parameter.Name == "orgIds").Value;
        Assert.Equal(new[] { orgId }, organisationIds);
        Assert.DoesNotContain("org_buildzync_dev", organisationIds);
    }

    [Fact]
    public void Empty_ledger_produces_no_cleanup_statements()
    {
        var ledger = new M2AcceptanceLedger("m2pg0123abcd");
        Assert.Empty(M2AcceptanceCleanup.Statements(ledger));
    }

    [Fact]
    public void Recovery_procedure_names_one_token_and_forbids_dropping_a_database()
    {
        const string token = "m2pg0123abcd";
        var procedure = M2AcceptanceCleanup.ManualRecoveryProcedure(token);
        Assert.Contains("Do not drop the database.", procedure, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP DATABASE", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(token, procedure, StringComparison.Ordinal);
        Assert.DoesNotContain("buildzync_dev", procedure, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", procedure, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SELECT id, full_name", procedure, StringComparison.Ordinal);
        Assert.True(procedure.IndexOf("quotation_line_items", StringComparison.Ordinal)
            < procedure.IndexOf("delete quotations", StringComparison.Ordinal));
        Assert.True(procedure.IndexOf("delete users", StringComparison.Ordinal)
            > procedure.IndexOf("delete organisations", StringComparison.Ordinal));
    }

    [Fact]
    public void Manifest_records_ids_without_a_connection_string_and_is_removed()
    {
        var ledger = new M2AcceptanceLedger("m2pg0123abcd");
        ledger.RegisterUser(ledger.UserPrefix + new string('d', 32));
        ledger.PublishManifest();
        try
        {
            var text = File.ReadAllText(ledger.ManifestPath);
            Assert.Contains(ledger.RunToken, text, StringComparison.Ordinal);
            Assert.Contains("Do not drop the database.", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Password=", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Host=", text, StringComparison.Ordinal);
        }
        finally
        {
            ledger.DeleteManifest();
        }

        Assert.False(File.Exists(ledger.ManifestPath));
    }
}
