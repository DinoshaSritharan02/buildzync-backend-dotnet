using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Infrastructure.Identity;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public sealed class GoogleJwksSigningKeyProviderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Valid_fixture_signed_token_is_checked_with_discovery_jwks_and_cached_keys()
    {
        using var rsa = RSA.Create(2048);
        var handler = new FixtureHandler(Metadata(), Jwks(rsa));
        using var provider = new GoogleJwksSigningKeyProvider(new HttpClient(handler));
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], provider);
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            rsa,
            GoogleOidcIssuers.Accounts,
            "test-owner-client",
            "fixture-subject",
            "fixture-nonce",
            "owner@example.test",
            Now.AddMinutes(-1),
            Now.AddMinutes(4),
            emailVerified: true);

        var result = await authenticator.ValidateAsync(token, "test-owner-client", "fixture-nonce", Now);
        var repeated = await authenticator.ValidateAsync(token, "test-owner-client", "fixture-nonce", Now);

        Assert.True(result.Accepted);
        Assert.True(result.Subject!.EmailVerified);
        Assert.True(repeated.Accepted);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Unexpected_discovery_issuer_fails_closed_without_fetching_jwks()
    {
        using var rsa = RSA.Create(2048);
        var handler = new FixtureHandler(
            Metadata("https://attacker.invalid"),
            Jwks(rsa));
        using var provider = new GoogleJwksSigningKeyProvider(new HttpClient(handler));
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], provider);
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            rsa,
            GoogleOidcIssuers.Accounts,
            "test-owner-client",
            "fixture-subject",
            "fixture-nonce",
            null,
            Now.AddMinutes(-1),
            Now.AddMinutes(4),
            keyId: "attacker-controlled-kid");

        var result = await authenticator.ValidateAsync(token, "test-owner-client", "fixture-nonce", Now);

        Assert.False(result.Accepted);
        Assert.Equal(GoogleIdTokenFailure.SigningKeysUnavailable, result.Failure);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Unknown_key_id_is_rejected_without_accepting_another_signing_key()
    {
        using var trusted = RSA.Create(2048);
        using var attacker = RSA.Create(2048);
        var handler = new FixtureHandler(Metadata(), Jwks(trusted));
        using var provider = new GoogleJwksSigningKeyProvider(new HttpClient(handler));
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], provider);
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            attacker,
            GoogleOidcIssuers.Accounts,
            "test-owner-client",
            "attacker-subject",
            "fixture-nonce",
            null,
            Now.AddMinutes(-1),
            Now.AddMinutes(4));

        var result = await authenticator.ValidateAsync(token, "test-owner-client", "fixture-nonce", Now);

        Assert.False(result.Accepted);
        Assert.Equal(GoogleIdTokenFailure.InvalidSignature, result.Failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Discovery_network_failure_or_http_timeout_returns_provider_unavailable(bool timeout)
    {
        using var rsa = RSA.Create(2048);
        var handler = new FailingHandler(timeout);
        using var provider = new GoogleJwksSigningKeyProvider(new HttpClient(handler));
        var authenticator = new IdentityModelGoogleIdTokenAuthenticator([GoogleOidcIssuers.Accounts], provider);
        var token = GoogleIdTokenFixtureSigner.CreateToken(
            rsa,
            GoogleOidcIssuers.Accounts,
            "test-owner-client",
            "fixture-subject",
            "fixture-nonce",
            null,
            Now.AddMinutes(-1),
            Now.AddMinutes(4));

        var result = await authenticator.ValidateAsync(token, "test-owner-client", "fixture-nonce", Now);

        Assert.False(result.Accepted);
        Assert.Equal(GoogleIdTokenFailure.SigningKeysUnavailable, result.Failure);
    }

    private static string Metadata(string issuer = GoogleJwksSigningKeyProvider.ExpectedIssuer) =>
        JsonSerializer.Serialize(new
        {
            issuer,
            jwks_uri = GoogleJwksSigningKeyProvider.ExpectedJwksAddress
        });

    private static string Jwks(RSA rsa)
    {
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        return JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new
                {
                    kid = GoogleIdTokenFixtureSigner.TestKeyId,
                    kty = "RSA",
                    alg = "RS256",
                    use = "sig",
                    n = Base64Url(parameters.Modulus!),
                    e = Base64Url(parameters.Exponent!)
                }
            }
        });
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class FixtureHandler(string metadata, string jwks) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            var body = request.RequestUri?.AbsoluteUri switch
            {
                GoogleJwksSigningKeyProvider.DiscoveryAddress => metadata,
                GoogleJwksSigningKeyProvider.ExpectedJwksAddress => jwks,
                _ => throw new InvalidOperationException("Unexpected outbound URI in test.")
            };

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            response.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
            {
                MaxAge = TimeSpan.FromMinutes(10)
            };
            return Task.FromResult(response);
        }
    }

    private sealed class FailingHandler(bool timeout) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => timeout
            ? Task.FromException<HttpResponseMessage>(new TaskCanceledException("Synthetic HTTP timeout."))
            : Task.FromException<HttpResponseMessage>(new HttpRequestException("Synthetic provider outage."));
    }
}
