var builder = DistributedApplication.CreateBuilder(args);

// Fixed hostname/port so the issuer claim in every token stays stable across
// browser access (React SPAs), container-to-container access (Keycloak -> Mailpit),
// and this-machine access (the two .NET APIs validating tokens). A dynamic Aspire-assigned
// port here would make the token "iss" claim disagree with what the APIs expect.
const string keycloakPublicUrl = "http://localhost:8080";
const string realmName = "enterprise-poc";

var keycloakAdminUser = builder.AddParameter("keycloak-admin-user", "admin");
var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", "admin", secret: true);

var keycloak = builder
    .AddKeycloakContainer("keycloak", userName: keycloakAdminUser, password: keycloakAdminPassword, port: 8080)
    .WithDataVolume()
    .WithHostname(keycloakPublicUrl)
    .WithImport("../../keycloak/realm-export.json")
    .WithBindMount("../../keycloak/themes", "/opt/keycloak/themes", isReadOnly: true)
    .WithEnvironment("KC_SPI_THEME_CACHE_THEMES", "false")
    .WithEnvironment("KC_SPI_THEME_CACHE_TEMPLATES", "false")
    .WithEnvironment("KC_SPI_THEME_STATIC_MAX_AGE", "-1")
    .WithLifetime(ContainerLifetime.Persistent)
    // AddKeycloakContainer's `port` parameter only sets the container's internal port; without this,
    // Aspire assigns a random host port, which would disagree with the fixed KC_HOSTNAME above and
    // break every issuer/redirect_uri comparison. Pin the host-side mapping to the same 8080.
    .WithEndpoint("http", endpoint => endpoint.Port = 8080);

var realm = keycloak.AddRealm(realmName, realm: realmName);

var mail = builder
    .AddContainer("mail", "axllent/mailpit")
    .WithHttpEndpoint(port: 8025, targetPort: 8025, name: "web")
    .WithEndpoint(port: 1025, targetPort: 1025, name: "smtp")
    .WithLifetime(ContainerLifetime.Persistent);

var customerApi = builder
    .AddProject<Projects.CustomerApi>("customer-api")
    .WithEnvironment("Keycloak:Authority", $"{keycloakPublicUrl}/realms/{realmName}")
    .WithEnvironment("Keycloak:Audience", "customer-api")
    .WaitFor(keycloak);

var adminApi = builder
    .AddProject<Projects.AdminApi>("admin-api")
    .WithEnvironment("Keycloak:Authority", $"{keycloakPublicUrl}/realms/{realmName}")
    .WithEnvironment("Keycloak:Audience", "admin-api")
    .WithEnvironment("Services:CustomerApi", customerApi.GetEndpoint("http"))
    .WithEnvironment("Keycloak:ServiceAccount:ClientId", "admin-api")
    // Dev-only static secret matching the admin-api confidential client in realm-export.json.
    // In a real deployment this would come from a secret store, not source control.
    .WithEnvironment("Keycloak:ServiceAccount:ClientSecret", "admin-api-dev-secret")
    .WaitFor(keycloak)
    .WithReference(customerApi);

var customerPortal = builder
    .AddNpmApp("customer-portal", "../web/customer-portal", "dev")
    .WithHttpEndpoint(env: "PORT", port: 5173)
    .WithEnvironment("VITE_KEYCLOAK_URL", keycloakPublicUrl)
    .WithEnvironment("VITE_KEYCLOAK_REALM", realmName)
    .WithEnvironment("VITE_KEYCLOAK_CLIENT_ID", "customer-portal")
    .WithEnvironment("VITE_API_URL", customerApi.GetEndpoint("http"))
    .WithExternalHttpEndpoints()
    .WaitFor(keycloak)
    .WithReference(customerApi);

var adminPortal = builder
    .AddNpmApp("admin-portal", "../web/admin-portal", "dev")
    .WithHttpEndpoint(env: "PORT", port: 5174)
    .WithEnvironment("VITE_KEYCLOAK_URL", keycloakPublicUrl)
    .WithEnvironment("VITE_KEYCLOAK_REALM", realmName)
    .WithEnvironment("VITE_KEYCLOAK_CLIENT_ID", "admin-portal")
    .WithEnvironment("VITE_API_URL", adminApi.GetEndpoint("http"))
    .WithExternalHttpEndpoints()
    .WaitFor(keycloak)
    .WithReference(adminApi);

builder.Build().Run();
