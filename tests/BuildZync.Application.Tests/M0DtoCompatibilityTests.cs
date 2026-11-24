using System.Text.Json;
using System.Text.Json.Nodes;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Contracts.Modules.Identity;

namespace BuildZync.Application.Tests;

/// <summary>Selected design-candidate compatibility, not owner-approved or cross-language parity.</summary>
public class M0DtoCompatibilityTests
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContractFixtures", name));

    [Fact]
    public void Synthetic_snapshot_matches_versioned_consumer_fixture_json()
    {
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("active-project-synthetic-v1.json")),
            JsonSerializer.SerializeToNode(ActiveProjectSyntheticFixture.ColomboVilla, Wire)));
    }

    [Fact]
    public void Synthetic_json_round_trip_preserves_identity_money_status_and_milestones()
    {
        var json = Fixture("active-project-synthetic-v1.json");
        var snapshot = JsonSerializer.Deserialize<ActiveProjectSnapshotDto>(json, Wire)!;
        Assert.Equal(SyntheticFixtureIds.ProjectId, snapshot.ProjectId);
        Assert.Equal(SyntheticFixtureIds.OrganisationId, snapshot.OrganisationId);
        Assert.Equal("Active", snapshot.LifecycleStatus);
        Assert.Equal("4500000000", snapshot.ContractValue!.AmountMinorUnits);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonSerializer.SerializeToNode(snapshot, Wire)));
    }

    [Theory]
    [InlineData("projectId")]
    [InlineData("organisationId")]
    [InlineData("ownerUserId")]
    [InlineData("contractorPmUserId")]
    [InlineData("assignedSupervisorUserId")]
    [InlineData("lifecycleStatus")]
    [InlineData("contractValue")]
    [InlineData("milestones")]
    public void Fixture_parity_detects_removed_or_changed_boundary_fields(string field)
    {
        var expected = JsonNode.Parse(Fixture("active-project-synthetic-v1.json"))!;
        var actual = JsonSerializer.SerializeToNode(ActiveProjectSyntheticFixture.ColomboVilla, Wire)!;
        actual.AsObject().Remove(field);
        Assert.False(JsonNode.DeepEquals(expected, actual));
        actual[field] = "incompatible-contract-mutation";
        Assert.False(JsonNode.DeepEquals(expected, actual));
    }

    [Theory]
    [InlineData("FlutterOwner", "OWNER")]
    [InlineData("AngularContractor", "CONTRACTOR_PM")]
    public void Google_attempt_request_matches_selected_OpenAPI_component(string platform, string category)
    {
        var request = new GoogleAttemptRequest(platform, category, "/home");
        Assert.True(MatchesAttemptSchema(JsonSerializer.SerializeToNode(request, Wire)!));
        Assert.True(MatchesAttemptSchema(JsonNode.Parse($$"""{"clientPlatform":"{{platform}}","requestedCategory":"{{category}}"}""")!));
    }

    [Theory]
    [InlineData("missing-platform")]
    [InlineData("missing-category")]
    [InlineData("numeric-platform")]
    [InlineData("unknown-role")]
    [InlineData("unknown-platform")]
    [InlineData("null-required")]
    [InlineData("extra-field")]
    [InlineData("null-optional")]
    public void OpenAPI_candidate_rejects_breaking_field_enum_type_and_null_mutations(string mutation)
    {
        var node = JsonSerializer.SerializeToNode(new GoogleAttemptRequest("FlutterOwner", "OWNER", "/home"), Wire)!;
        switch (mutation)
        {
            case "missing-platform": node.AsObject().Remove("clientPlatform"); break;
            case "missing-category": node.AsObject().Remove("requestedCategory"); break;
            case "numeric-platform": node["clientPlatform"] = 42; break;
            case "unknown-role": node["requestedCategory"] = "ProjectOwner"; break;
            case "unknown-platform": node["clientPlatform"] = "AdminAngular"; break;
            case "null-required": node["requestedCategory"] = null; break;
            case "extra-field": node["organisationId"] = "untrusted"; break;
            case "null-optional": node["returnRoute"] = null; break;
        }
        Assert.False(MatchesAttemptSchema(node));
    }

    [Fact]
    public void Optional_null_serialization_gap_is_recorded_without_claiming_full_parity()
    {
        // The design permits omission, not explicit null. Default web serialization emits null.
        // Keep this incompatibility visible until the owning M1 contract is reviewed.
        var request = JsonSerializer.SerializeToNode(new GoogleAttemptRequest("FlutterOwner", "OWNER"), Wire)!;
        Assert.True(request.AsObject().ContainsKey("returnRoute"));
        Assert.False(MatchesAttemptSchema(request));
    }

    [Fact]
    public void Google_receipt_preserves_UTC_timestamp_and_required_string_fields()
    {
        var now = new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero);
        var receipt = new GoogleAttemptReceipt("synthetic-attempt", "synthetic-state", "synthetic-nonce", now);
        var json = JsonSerializer.SerializeToElement(receipt, Wire);
        Assert.Equal(now, json.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal("synthetic-attempt", json.GetProperty("attemptId").GetString());
        Assert.Equal("synthetic-state", json.GetProperty("state").GetString());
        Assert.Equal("synthetic-nonce", json.GetProperty("nonce").GetString());
    }

    [Fact]
    public void Error_extension_naming_gap_remains_explicit()
    {
        var json = JsonSerializer.SerializeToElement(new ApiProblem
        { Title = "Denied", Status = 403, Code = "access_denied", TraceId = "synthetic-trace" }, Wire);
        Assert.Equal("about:blank", json.GetProperty("type").GetString());
        Assert.Equal(403, json.GetProperty("status").GetInt32());
        Assert.Equal("access_denied", json.GetProperty("code").GetString());
        Assert.Equal("synthetic-trace", json.GetProperty("traceId").GetString());
        Assert.False(json.TryGetProperty("errorCode", out _)); // v2.4 proposes errorCode, not code
        Assert.Equal("PROVISIONAL", ApiProblem.ContractMaturity);
    }

    // Narrow validator for this flat string/enum schema only; not a general JSON Schema engine.
    private static bool MatchesAttemptSchema(JsonNode node)
    {
        var schema = JsonNode.Parse(Fixture("google-attempt.schema.json"))!;
        if (node is not JsonObject obj) return false;
        var properties = schema["properties"]!.AsObject();
        foreach (var required in schema["required"]!.AsArray())
            if (!obj.ContainsKey(required!.GetValue<string>())) return false;
        foreach (var (key, value) in obj)
        {
            if (!properties.TryGetPropertyValue(key, out var rule)
                || value is not JsonValue scalar || !scalar.TryGetValue<string>(out var text)) return false;
            if (rule!["enum"] is JsonArray values && !values.Any(v => v!.GetValue<string>() == text)) return false;
        }
        return true;
    }
}
