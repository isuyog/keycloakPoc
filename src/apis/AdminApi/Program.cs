using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenApi();

var keycloakAuthority = builder.Configuration["Keycloak:Authority"]
    ?? throw new InvalidOperationException("Keycloak:Authority is not configured.");
var audience = builder.Configuration["Keycloak:Audience"] ?? "admin-api";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = keycloakAuthority;
        options.Audience = audience;
        options.RequireHttpsMetadata = false; // dev-only: Keycloak container runs on plain HTTP
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateAudience = true,
            ValidAudience = audience,
            NameClaimType = "preferred_username",
            RoleClaimType = "roles",
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (context.Principal?.Identity is ClaimsIdentity identity)
                {
                    var realmAccess = context.Principal.FindFirst("realm_access")?.Value;
                    if (realmAccess is not null)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(realmAccess);
                        if (doc.RootElement.TryGetProperty("roles", out var roles))
                        {
                            foreach (var role in roles.EnumerateArray())
                            {
                                identity.AddClaim(new Claim("roles", role.GetString() ?? string.Empty));
                            }
                        }
                    }
                }

                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdminOnly", p => p.RequireRole("admin"));

builder.Services.AddHttpClient("customer-api", client =>
{
    var baseUrl = builder.Configuration["Services:CustomerApi"]
        ?? throw new InvalidOperationException("Services:CustomerApi is not configured.");
    client.BaseAddress = new Uri(baseUrl);
});
builder.Services.AddHttpClient("keycloak-token", client =>
{
    client.BaseAddress = new Uri(keycloakAuthority);
});

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Ok(new { service = "admin-api", status = "healthy" }));

// Admin-only: demonstrates strict RBAC on the admin surface (evaluation §8).
app.MapGet("/api/admin/users", (ClaimsPrincipal user) =>
{
    var users = new[]
    {
        new { Id = "u1", Username = "alice", Roles = new[] { "customer" } },
        new { Id = "u2", Username = "bob", Roles = new[] { "manager" } },
    };
    return Results.Ok(users);
}).RequireAuthorization("AdminOnly");

// Demonstrates service-to-service auth (evaluation §11): AdminApi fetches its own client-credentials
// token from Keycloak using its service-account client, then calls CustomerApi's internal endpoint.
// CustomerApi validates the signed JWT and reads AdminApi's service-account roles - no shared secret
// or session context is passed between the two services, only the signed token.
app.MapGet("/api/admin/customer-summary", async (IHttpClientFactory httpClientFactory, IConfiguration config) =>
{
    var tokenClient = httpClientFactory.CreateClient("keycloak-token");
    var clientId = config["Keycloak:ServiceAccount:ClientId"] ?? "admin-api";
    var clientSecret = config["Keycloak:ServiceAccount:ClientSecret"]
        ?? throw new InvalidOperationException("Keycloak:ServiceAccount:ClientSecret is not configured.");

    var tokenResponse = await tokenClient.PostAsync(
        "/protocol/openid-connect/token",
        new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        }));
    tokenResponse.EnsureSuccessStatusCode();

    var tokenPayload = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
    if (tokenPayload?.AccessToken is null)
    {
        return Results.Problem("Failed to obtain service-account token from Keycloak.");
    }

    var customerApiClient = httpClientFactory.CreateClient("customer-api");
    customerApiClient.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", tokenPayload.AccessToken);

    var summary = await customerApiClient.GetFromJsonAsync<object>("/api/internal/summary");
    return Results.Ok(summary);
}).RequireAuthorization("AdminOnly");

app.Run();

record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
