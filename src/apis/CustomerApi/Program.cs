using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenApi();

var keycloakAuthority = builder.Configuration["Keycloak:Authority"]
    ?? throw new InvalidOperationException("Keycloak:Authority is not configured.");
var audience = builder.Configuration["Keycloak:Audience"] ?? "customer-api";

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
        // Keycloak puts realm roles under realm_access.roles, not a flat "roles" claim.
        // Promote them into individual "roles" claims so ASP.NET Core role checks work natively.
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
    .AddPolicy("CustomerOrAbove", p => p.RequireRole("customer", "manager", "admin"))
    .AddPolicy("ManagerOrAbove", p => p.RequireRole("manager", "admin"));

var app = builder.Build();

app.MapDefaultEndpoints();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

// Anonymous: proves the API is reachable without a token.
app.MapGet("/", () => Results.Ok(new { service = "customer-api", status = "healthy" }));

// Any authenticated customer/manager/admin: demonstrates a valid Keycloak-issued JWT is required (evaluation §6 Token Management).
app.MapGet("/api/profile", (ClaimsPrincipal user) =>
{
    return Results.Ok(new
    {
        subject = user.FindFirst("sub")?.Value,
        username = user.Identity?.Name,
        email = user.FindFirst("email")?.Value,
        roles = user.FindAll("roles").Select(c => c.Value),
    });
}).RequireAuthorization("CustomerOrAbove");

// Manager/admin only: demonstrates RBAC enforcement on a shared backend (evaluation §8 Authorization & RBAC).
app.MapGet("/api/orders", (ClaimsPrincipal user) =>
{
    var orders = new[]
    {
        new { Id = 1, Customer = "Acme Corp", Total = 1250.00m },
        new { Id = 2, Customer = "Globex", Total = 430.50m },
    };
    return Results.Ok(orders);
}).RequireAuthorization("ManagerOrAbove");

// Called by AdminApi's service account (client_credentials) to demonstrate signed service-to-service role propagation (evaluation §11).
app.MapGet("/api/internal/summary", (ClaimsPrincipal user) =>
{
    return Results.Ok(new
    {
        calledBy = user.Identity?.Name,
        roles = user.FindAll("roles").Select(c => c.Value),
        totalOrders = 2,
        totalRevenue = 1680.50m,
    });
}).RequireAuthorization("ManagerOrAbove");

app.Run();
