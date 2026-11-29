using System.IdentityModel.Tokens.Jwt;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using S2S.Core.Business.Authentication;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Management.Api.Authentication;
using S2S.Security.Password;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class GoogleOAuthTests : PartnerApiFixture
{
    private const string Password = "OAuth-fixture-password-123!";
    private const string ClientId = "oauth-test-client";
    private readonly FakeGoogle _google = new();

    protected override void ConfigureOAuth(WebApplicationBuilder builder)
    {
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OAuth:Google:Enabled"] = "true", ["OAuth:Google:ClientId"] = ClientId,
            ["OAuth:Google:ClientSecret"] = "test-client-secret",
            ["OAuth:Google:PublicBaseUrl"] = "http://localhost:8083",
            ["OAuth:Google:FrontendBaseUrl"] = "http://localhost:5173"
        });
        builder.Services.AddGoogleOAuth(builder.Configuration);
        builder.Services.PostConfigure<OpenIdConnectOptions>(GoogleOAuthOptions.Scheme, options =>
        {
            options.Configuration = new OpenIdConnectConfiguration
            {
                Issuer = "https://accounts.google.com",
                AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth",
                TokenEndpoint = "https://google-fixture.invalid/token"
            };
            options.Configuration.SigningKeys.Add(_google.Key);
            // ASP.NET has already initialized the default manager before this
            // test PostConfigure callback. Replace it as well as Configuration.
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(options.Configuration);
            options.Backchannel = new HttpClient(_google);
        });
    }

    private async Task SetPasswordAsync(Guid id)
    {
        using var scope = Services.CreateScope();
        var hash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);
        await Db.ExecuteCommandAsync("update users set password_hash = @hash where id = @id", new { id, hash });
    }

    private async Task<(string Code, string Verifier)> FlowAsync(Guid? link = null, string subject = "google-subject-1")
    {
        if (link.HasValue) await SetPasswordAsync(link.Value);
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var prepared = await DataAsync(await SendAsync(HttpMethod.Post,
            "/api/v1/auth/oauth/google/" + (link.HasValue ? "link" : "prepare"),
            new { CodeChallenge = OAuthBusiness.Challenge(verifier), State = state, CurrentPassword = Password },
            user: link, anonymous: !link.HasValue));
        var start = new Uri(prepared.GetProperty("authorizationUrl").GetString()!);
        var challenge = await Client.GetAsync(start.PathAndQuery);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var authorization = challenge.Headers.Location!;
        var query = QueryHelpers.ParseQuery(authorization.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("http://localhost:8083" + GoogleOAuthOptions.CallbackPath, query["redirect_uri"]);
        _google.Nonce = query["nonce"].ToString();
        _google.ExpectedChallenge = query["code_challenge"].ToString();
        _google.Subject = subject;
        var callback = await Client.GetAsync(QueryHelpers.AddQueryString(GoogleOAuthOptions.CallbackPath,
            new Dictionary<string, string?> { ["state"] = query["state"], ["code"] = "fixture-code" }));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Contains("no-store", callback.Headers.CacheControl!.ToString());
        var result = QueryHelpers.ParseQuery(callback.Headers.Location!.Fragment.TrimStart('#'));
        Assert.False(result.ContainsKey("error"), callback.Headers.Location.ToString());
        Assert.Equal(state, result["state"]);
        Assert.DoesNotContain("access_token", callback.Headers.Location.ToString());
        return (result["code"].ToString(), verifier);
    }

    private Task<HttpResponseMessage> ExchangeAsync((string Code, string Verifier) ticket, Guid? user = null) =>
        SendAsync(HttpMethod.Post, "/api/v1/auth/oauth/exchange", new { ticket.Code, CodeVerifier = ticket.Verifier },
            user: user, anonymous: !user.HasValue);

    [Fact]
    public async Task Link_Login_Refresh_AndUnlink_PreservePermissionsAndRevokeSessions()
    {
        var linked = await DataAsync(await ExchangeAsync(await FlowAsync(Publisher), Publisher));
        Assert.True(linked.GetProperty("linked").GetBoolean());
        var identities = await DataAsync(await SendAsync(HttpMethod.Get, "/api/v1/auth/oauth/identities", user: Publisher));
        Assert.Single(identities.EnumerateArray());
        var login = await DataAsync(await ExchangeAsync(await FlowAsync()));
        var session = login.GetProperty("session");
        Assert.Equal(Publisher, session.GetProperty("userId").GetGuid());
        Assert.Equal(nameof(SystemRole.Publisher), session.GetProperty("role").GetString());
        var token = session.GetProperty("accessToken").GetString()!;
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Authorization = new("Bearer", token);
        var me = await DataAsync(await Client.SendAsync(meRequest));
        Assert.DoesNotContain(me.GetProperty("permissions").EnumerateArray(), p => p.GetString() == "users.create");
        var refresh = session.GetProperty("refreshToken").GetString();
        await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/auth/refresh", new { RefreshToken = refresh }, anonymous: true));
        await DataAsync(await SendAsync(HttpMethod.Delete, "/api/v1/auth/oauth/google/link", new { CurrentPassword = Password }, Publisher));
        using var oldSession = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        oldSession.Headers.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.SendAsync(oldSession)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ExchangeAsync(await FlowAsync())).StatusCode);
    }

    [Fact]
    public async Task WrongPkce_DoesNotConsumeCode_AndConcurrentReplayOnlySucceedsOnce()
    {
        var ticket = await FlowAsync(Publisher);
        var wrong = await ExchangeAsync((ticket.Code, new string('a', 43)), Publisher);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ExchangeAsync(ticket, Publisher)));
        Assert.Single(results.Where(r => r.IsSuccessStatusCode));
        Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task UnlinkedIdentity_CannotTakeOverMatchingEmail_AndCannotMoveBetweenUsers()
    {
        _google.Email = (await new UserRepository(Db).GetByIdAsync(Publisher))!.Email;
        var unlinked = await ExchangeAsync(await FlowAsync());
        Assert.Equal(HttpStatusCode.Forbidden, unlinked.StatusCode);
        Assert.Contains("oauth_not_linked", await unlinked.Content.ReadAsStringAsync());
        await DataAsync(await ExchangeAsync(await FlowAsync(Publisher), Publisher));
        Assert.Equal(HttpStatusCode.Conflict, (await ExchangeAsync(await FlowAsync(OtherPublisher), OtherPublisher)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ExchangeAsync(await FlowAsync(Publisher, "another-subject"), Publisher)).StatusCode);
    }

    [Fact]
    public async Task ExpiredCode_LoggedOutLink_AndLockedUserAreRejected()
    {
        var expired = await FlowAsync(Publisher);
        await Db.ExecuteCommandAsync("update oauth_login_tickets set expires_at = now() - interval '1 minute'");
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(expired, Publisher)).StatusCode);
        var loggedOut = await FlowAsync(Publisher);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ExchangeAsync(loggedOut)).StatusCode);
        var revoked = await FlowAsync(Publisher);
        await new UserRepository(Db).RevokeTokensAsync(Publisher);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ExchangeAsync(revoked, Publisher)).StatusCode);
        // A fresh token with the incremented version is needed to finish a new link.
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OAuthRepository>().LinkAsync(Publisher, "google-subject-1", "fixture@example.invalid", default);
        await Db.ExecuteCommandAsync("update users set status = 2 where id = @id", new { id = Publisher });
        Assert.Equal(HttpStatusCode.Forbidden, (await ExchangeAsync(await FlowAsync())).StatusCode);
    }

    [Fact]
    public async Task MissingCorrelationAndForgedStart_AreRejected_AndLinkRequiresPassword()
    {
        var callback = await Client.GetAsync(GoogleOAuthOptions.CallbackPath + "?state=forged&code=forged");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Contains("error=oauth_failed", callback.Headers.Location!.Fragment);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.GetAsync("/api/v1/auth/oauth/google/start?request=forged")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/v1/auth/oauth/google/link", new { }, anonymous: true)).StatusCode);
        await SetPasswordAsync(Publisher);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/v1/auth/oauth/google/link",
            new { CodeChallenge = new string('a', 43), State = new string('b', 43), CurrentPassword = "wrong" }, Publisher)).StatusCode);
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("email")]
    public async Task InvalidOidcIdentity_IsNeverIssuedAHandoffCode(string invalid)
    {
        var prepared = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/auth/oauth/google/prepare",
            new { CodeChallenge = new string('a', 43), State = new string('b', 43) }, anonymous: true));
        var start = new Uri(prepared.GetProperty("authorizationUrl").GetString()!);
        var response = await Client.GetAsync(start.PathAndQuery);
        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        _google.Nonce = query["nonce"].ToString();
        _google.ExpectedChallenge = query["code_challenge"].ToString();
        _google.Invalid = invalid;
        var callback = await Client.GetAsync(QueryHelpers.AddQueryString(GoogleOAuthOptions.CallbackPath,
            new Dictionary<string, string?> { ["state"] = query["state"], ["code"] = "fixture-code" }));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Contains("error=", callback.Headers.Location!.Fragment);
        Assert.DoesNotContain("code=", callback.Headers.Location.Fragment);
    }

    private sealed class FakeGoogle : HttpMessageHandler
    {
        public RsaSecurityKey Key { get; } = new(RSA.Create(2048)) { KeyId = "google-fixture" };
        public string Nonce = "", ExpectedChallenge = "", Subject = "google-subject-1", Email = "fixture@example.invalid", Invalid = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("fixture-code", form["code"]);
            Assert.Equal("authorization_code", form["grant_type"]);
            Assert.Equal(ExpectedChallenge, OAuthBusiness.Challenge(form["code_verifier"].ToString()));
            Assert.Equal("http://localhost:8083" + GoogleOAuthOptions.CallbackPath, form["redirect_uri"]);
            var jwt = new JwtSecurityToken(
                issuer: Invalid == "issuer" ? "https://attacker.invalid" : "https://accounts.google.com",
                audience: Invalid == "audience" ? "other-client" : ClientId,
                claims: [new("sub", Subject), new("email", Email),
                    new(JwtRegisteredClaimNames.Iat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
                    new("email_verified", Invalid == "email" ? "false" : "true", ClaimValueTypes.Boolean),
                    new("nonce", Invalid == "nonce" ? "wrong-nonce" : Nonce)],
                notBefore: DateTime.UtcNow.AddSeconds(-5), expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(Key, SecurityAlgorithms.RsaSha256));
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                access_token = "provider-access-token", token_type = "Bearer", expires_in = 300,
                id_token = new JwtSecurityTokenHandler().WriteToken(jwt)
            }) };
        }
    }
}
