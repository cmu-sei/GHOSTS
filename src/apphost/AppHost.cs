using System.Runtime.InteropServices;

var basePassword = "Scotty@@1!";
var builder = DistributedApplication.CreateBuilder(args);

// Inner DinD containers (n8n, clients, etc.) resolve host.docker.internal to the
// devcontainer, NOT the Mac. Ollama runs on the Mac — one hop further out — so map a
// dedicated `host.ollama` name to Docker Desktop's host-gateway IP and hand it to the
// n8n container explicitly (host-gateway from the inner daemon would be the
// devcontainer, so it must be a concrete IP). Override Ollama:HostIp if Docker
// Desktop's gateway differs (curl-test candidates: 192.168.65.254, then 192.168.65.2).
var ollamaHostIp = builder.Configuration["Ollama:HostIp"] ?? "192.168.65.254";

var postgresUsername = builder.AddParameter("PostgresUsername", "ghosts", false);
var postgresPassword = builder.AddParameter("PostgresPassword", basePassword, false);

var postgres = builder.AddPostgres("postgres", userName: postgresUsername, password: postgresPassword)
    .WithImageTag("17")
    // Postgres 17 keeps its data in /var/lib/postgresql/data (18 moved it), so mount there explicitly
    .WithVolume("ghosts-postgres17-data", "/var/lib/postgresql/data")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithContainerName("ghosts-postgres")
    .WithPgAdmin(pgAdmin =>
    {
        pgAdmin.WithEndpoint("http", endpoint => endpoint.Port = 33000);
    });

var db = postgres.AddDatabase("ghosts");
var dbPandora = postgres.AddDatabase("pandora");

var qdrant = builder.AddContainer("qdrant", "qdrant/qdrant")
    .WithContainerName("qdrant")
    .WithHttpEndpoint(port: 6333, targetPort: 6333, name: "http");

// Workaround: SkiaSharp.NativeAssets.Linux 3.x native lib references FreeType symbols
// but doesn't declare libfreetype as a NEEDED dependency, so LD_PRELOAD is required on ARM64
var freetypeLib = RuntimeInformation.OSArchitecture == Architecture.Arm64
    ? "/lib/aarch64-linux-gnu/libfreetype.so.6"
    : "";

// Dashboard groups: visual nesting only, so each site and client still starts and stops on its own
var pandoraSites = builder.AddGroup("pandora-sites", "Pandora social and website instances");
var ghostsClients = builder.AddGroup("ghosts-clients", "GHOSTS Universal clients");

// A Pandora site for every template it has: each social theme and each website type, on 6360 and up.
// They are off until started from the dashboard, and share the pandora database and the content
// directory, so they show one world (users and posts are kept apart by theme).
(string Name, string Theme, int Port)[] pandoraThemes =
[
    ("facebook", "facebook", 6360), ("instagram", "instagram", 6361), ("discord", "discord", 6362), ("x", "x", 6363),
    ("linkedin", "linkedin", 6364), ("reddit", "reddit", 6365), ("youtube", "youtube", 6366), ("pandora-default", "default", 6367)
];
foreach (var (name, theme, port) in pandoraThemes)
{
    builder.AddProject<Projects.Ghosts_Pandora>(name)
        .WithParentRelationship(pandoraSites)
        .WithExplicitStart()
        .WaitFor(postgres)
        .WithReference(dbPandora, "PostgreSQL")
        .WithEnvironment("DATABASE_PROVIDER", "PostgreSQL")
        .WithEnvironment("MODE_TYPE", "social")
        .WithEnvironment("DEFAULT_THEME", theme)
        .WithEnvironment("GHOSTS_API_URL", "http://localhost:5000/api")
        .WithEnvironment("LD_PRELOAD", freetypeLib)
        .WithHttpEndpoint(port: port, name: "http", isProxied: false)
        .WithExternalHttpEndpoints();
}

(string Name, string SiteType, string SiteName, int Port)[] pandoraWebsites =
[
    ("news-site", "news", "Daily Chronicle", 6368), ("shopping-site", "shopping", "Harbor Market", 6369),
    ("sports-site", "sports", "Sideline Report", 6370), ("entertainment-site", "entertainment", "Marquee Daily", 6371)
];
foreach (var (name, siteType, siteName, port) in pandoraWebsites)
{
    builder.AddProject<Projects.Ghosts_Pandora>(name)
        .WithParentRelationship(pandoraSites)
        .WithExplicitStart()
        .WaitFor(postgres)
        .WithReference(dbPandora, "PostgreSQL")
        .WithEnvironment("DATABASE_PROVIDER", "PostgreSQL")
        .WithEnvironment("MODE_TYPE", "website")
        .WithEnvironment("SITE_TYPE", siteType)
        .WithEnvironment("SITE_NAME", siteName)
        .WithEnvironment("LD_PRELOAD", freetypeLib)
        .WithHttpEndpoint(port: port, name: "http", isProxied: false)
        .WithExternalHttpEndpoints();
}

// The terrain provider in development is the API's own GraySpace simulator (Terrain API 1.3.0); a range points it at a
// real GraySpace with its GRAYSPACE_API_TOKEN. The simulator downloads nothing, so ClientUrl here is only a placeholder.
var terrainToken = builder.AddParameter("TerrainToken", "dev-token", secret: true);

// The Chronicle link is off unless Chronicle:Url is set (for example to Ranger's Chronicle API, http://localhost:5285); its
// API key is the one Chronicle's Authorization:ApiKeys gives GHOSTS, named ghosts so that is the author of what it publishes.
var chronicleUrl = builder.Configuration["Chronicle:Url"] ?? string.Empty;
var chronicleApiKey = builder.AddParameter("ChronicleApiKey", builder.Configuration["Chronicle:ApiKey"] ?? string.Empty, secret: true);

var api = builder.AddProject<Projects.Ghosts_Api>("api")
    .WaitFor(postgres)
    .WithReference(db, "DefaultConnection")
    .WithEnvironment("ConnectionStrings__Provider", "PostgreSQL")
    .WithEnvironment("ASPNETCORE_URLS", "http://0.0.0.0:5000")
    // The frontend runs on 4222 under Aspire (4200 elsewhere), so allow that origin instead
    .WithEnvironment("CorsPolicy__Origins__0", "http://localhost:4222")
    .WithEnvironment("TerrainProvider__BaseUrl", "http://localhost:5000/stubs/grayspace")
    .WithEnvironment("TerrainProvider__Token", terrainToken)
    .WithEnvironment("TerrainProvider__GhostsApiUrl", "http://localhost:5000/api")
    .WithEnvironment("TerrainProvider__ClientUrl", "http://localhost:5000/client/ghosts-client-universal.zip")
    .WithEnvironment("TerrainProvider__EnableStub", "true")
    .WithEnvironment("Chronicle__Url", chronicleUrl)
    .WithEnvironment("Chronicle__ApiKey", chronicleApiKey)
    .WithHttpEndpoint(port: 5000, name: "http", isProxied: false)
    .WithExternalHttpEndpoints()
    .WithUrlForEndpoint("http", url =>
    {
        url.DisplayText = "API (Swagger)";
        url.Url = "http://localhost:5000/swagger";
    });

var mcp = builder.AddDockerfile("mcp", "../../", "src/tools/ghosts.tools.mcp/Dockerfile")
    .WaitFor(api)
    .WithContainerName("mcp")
    .WithEnvironment("GHOSTS_API_BASE_URL", "http://host.docker.internal:5000")
    .WithContainerRuntimeArgs("--add-host", "host.docker.internal:host-gateway")
    .WithHttpEndpoint(port: 5055, targetPort: 5055, name: "http", isProxied: false)
    .WithExternalHttpEndpoints();

// n8n uses a dedicated Postgres database for reproducible state
var n8nDb = postgres.AddDatabase("n8n-db", "n8n");

var n8nEncryptionKey = builder.AddParameter("N8nEncryptionKey", "ghosts-dev-encryption-key-change-in-prod", false);
var n8nOwnerPassword = builder.AddParameter("N8nOwnerPassword", basePassword, false);

// Configure n8n with Postgres backend
var n8n = builder.AddContainer("n8n", "docker.n8n.io/n8nio/n8n")
    .WithHttpEndpoint(port: 5678, targetPort: 5678, name: "http", isProxied: false)
    .WithEnvironment("DB_TYPE", "postgresdb")
    .WithEnvironment("DB_POSTGRESDB_HOST", "ghosts-postgres")
    .WithEnvironment("DB_POSTGRESDB_PORT", "5432")
    .WithEnvironment("DB_POSTGRESDB_DATABASE", "n8n")
    .WithEnvironment("DB_POSTGRESDB_USER", postgresUsername)
    .WithEnvironment("DB_POSTGRESDB_PASSWORD", postgresPassword)
    .WithEnvironment("N8N_ENCRYPTION_KEY", n8nEncryptionKey)
    .WithEnvironment("N8N_ENFORCE_SETTINGS_FILE_PERMISSIONS", "false")
    .WithEnvironment("N8N_SECURE_COOKIE", "false")
    .WithEnvironment("N8N_COMMUNITY_PACKAGES_ALLOW_TOOL_USAGE", "true")
    .WithEnvironment("N8N_ENABLE_API", "true")
    .WithEnvironment("N8N_DIAGNOSTICS_ENABLED", "false")
    .WithEnvironment("N8N_PORT", "5678")
    .WithEnvironment("N8N_PROTOCOL", "http")
    // Big Five study reports: the only directory the Read/Write Files node may touch (n8n blocks file access elsewhere by default).
    .WithEnvironment("N8N_RESTRICT_FILE_ACCESS_TO", "/home/node/bigfive-out")
    // The social workflows post to Pandora at $env.PANDORA_URL, so one set of files works wherever Pandora runs:
    // here it is the "facebook" project on the devcontainer's port 6360 (start it from the dashboard first);
    // on a range it is a site on the base internet.
    .WithEnvironment("PANDORA_URL", "http://host.docker.internal:6360")
    .WithEnvironment("N8N_BLOCK_ENV_ACCESS_IN_NODE", "false")
    .WithContainerName("n8n")
    // Reach the Mac's Ollama from inside this inner DinD container. host.docker.internal
    // points at the devcontainer, so map host.ollama -> Docker Desktop's host-gateway IP.
    // In the n8n UI, set the Ollama credential Base URL to http://host.ollama:11434.
    .WithContainerRuntimeArgs("--add-host", $"host.ollama:{ollamaHostIp}")
    // Workflow JSONs call the API as http://ghosts-api:5000 so a single set of files works
    // under both Compose (where ghosts-api is a service on the same network) and Aspire.
    // Here the API is a devcontainer project, so alias ghosts-api to the host-gateway.
    .WithContainerRuntimeArgs("--add-host", "ghosts-api:host-gateway")
    // Custom root CAs (TLS inspection) must be trusted inside the container too, or
    // workflow HTTPS calls fail with "unable to get local issuer certificate". The
    // wrapper entrypoint bundles /opt/ghosts-certs into NODE_EXTRA_CA_CERTS.
    .WithEntrypoint("tini")
    .WithArgs("--", "/bin/sh", "/bootstrap/scripts/n8n-entrypoint.sh")
    .WithBindMount("../../.devcontainer/certs", "/opt/ghosts-certs", isReadOnly: true)
    .WithBindMount("n8n_data", "/home/node/.n8n", isReadOnly: false)
    .WithBindMount("../../configuration/n8n-workflows", "/bootstrap/workflows", isReadOnly: true)
    .WithBindMount("../../configuration/n8n-bootstrap/scripts", "/bootstrap/scripts", isReadOnly: true)
    // Big Five study reports (experimental/bigfive) are written here by the "Big Five 5 - Analyze and Report" workflow.
    .WithBindMount("../../experimental/bigfive/out", "/home/node/bigfive-out", isReadOnly: false)
    .WithLifetime(ContainerLifetime.Persistent)
    .WaitFor(mcp)
    .WaitFor(postgres);

// Provisioner sidecar: creates owner account and imports workflows on first boot
var n8nProvisioner = builder.AddContainer("n8n-provisioner", "docker.n8n.io/n8nio/n8n")
    .WithEnvironment("DB_TYPE", "postgresdb")
    .WithEnvironment("DB_POSTGRESDB_HOST", "ghosts-postgres")
    .WithEnvironment("DB_POSTGRESDB_PORT", "5432")
    .WithEnvironment("DB_POSTGRESDB_DATABASE", "n8n")
    .WithEnvironment("DB_POSTGRESDB_USER", postgresUsername)
    .WithEnvironment("DB_POSTGRESDB_PASSWORD", postgresPassword)
    .WithEnvironment("N8N_ENCRYPTION_KEY", n8nEncryptionKey)
    .WithEnvironment("N8N_ENFORCE_SETTINGS_FILE_PERMISSIONS", "false")
    .WithEnvironment("N8N_OWNER_EMAIL", "ranger@admin.local")
    .WithEnvironment("N8N_OWNER_FIRST_NAME", "Ranger")
    .WithEnvironment("N8N_OWNER_LAST_NAME", "Admin")
    .WithEnvironment("N8N_OWNER_PASSWORD", n8nOwnerPassword)
    .WithEntrypoint("/bin/sh")
    .WithArgs("/bootstrap/scripts/provision-n8n.sh")
    .WithBindMount("n8n_data", "/home/node/.n8n", isReadOnly: false)
    .WithBindMount("../../configuration/n8n-workflows", "/bootstrap/workflows", isReadOnly: true)
    .WithBindMount("../../configuration/n8n-bootstrap/scripts", "/bootstrap/scripts", isReadOnly: true)
    .WaitFor(n8n);

// n8n workflows reach the API as http://ghosts-api:5000 (configured in workflow nodes),
// resolved via the ghosts-api host alias added to the n8n container above — not via
// Aspire service discovery, so no WithReference needed here.

// Wire API to reach n8n for workflow execution — use host.docker.internal since
// the API project runs inside a devcontainer and n8n exposes port 5678 on the host
api.WithEnvironment("N8N_API_URL", "http://host.docker.internal:5678/api/v1/workflows")
    .WithEnvironment("N8N_API_KEY_FILE", Path.GetFullPath("n8n_data/.api_key"));

var grafana = builder.AddContainer("grafana", "grafana/grafana")
    .WithHttpEndpoint(port: 3000, targetPort: 3000, name: "http")
    .WithContainerName("grafana")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithBindMount("../../configuration/grafana/datasources", "/etc/grafana/provisioning/datasources", isReadOnly: true)
    .WithBindMount("../../configuration/grafana/dashboards", "/etc/grafana/provisioning/dashboards", isReadOnly: true)
    .WithVolume("grafana-data", "/var/lib/grafana")
    .WithEnvironment("GF_AUTH_ANONYMOUS_ENABLED", "true")
    .WithEnvironment("GF_AUTH_ANONYMOUS_ORG_ROLE", "Admin")
    .WithEnvironment("GF_AUTH_DISABLE_LOGIN_FORM", "true")
    .WithEnvironment("GF_SECURITY_ALLOW_EMBEDDING", "true")
    .WithEnvironment("GF_SECURITY_X_FRAME_OPTIONS", "")
    .WaitFor(postgres);

// Baserow: low-code database that n8n workflows read/write via its REST API. The
// all-in-one image bundles its own Postgres/Redis, so it needs no shared-postgres wiring.
// Published on 8090, not 80: VS Code Dev Containers can't auto-forward privileged host
// ports, and BASEROW_PUBLIC_URL must match whatever URL the browser actually uses or
// Baserow builds broken signup/API links against the wrong host:port.
var baserow = builder.AddContainer("baserow", "baserow/baserow")
    .WithContainerName("baserow")
    .WithHttpEndpoint(port: 8090, targetPort: 80, name: "http", isProxied: false)
    .WithEnvironment("BASEROW_PUBLIC_URL", "http://localhost:8090")
    // n8n reaches Baserow by container name on Aspire's network (http://baserow, port 80
    // internally). Without this, Caddy's host matcher and Django's ALLOWED_HOSTS only
    // recognize BASEROW_PUBLIC_URL's host (localhost:8090), so /api/* requests with
    // Host: baserow fall through to the frontend and 404 instead of hitting the backend.
    .WithEnvironment("BASEROW_EXTRA_PUBLIC_URLS", "http://baserow")
    .WithVolume("baserow-data", "/baserow/data")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithUrlForEndpoint("http", url =>
    {
        url.DisplayText = "Baserow";
        url.Url = "http://localhost:8090/";
    });

// GHOSTS Universal Clients (built from source, demo/testing), off until started from the dashboard
var client1 = builder.AddDockerfile("ghosts-client-1", "../../", "src/Dockerfile-client-universal")
    .WithParentRelationship(ghostsClients)
    .WithExplicitStart()
    .WithContainerName("ghosts-client-1")
    // A real hostname, so the client reports "ghosts-client-1" and can be bound to a manifest host by name.
    .WithContainerRuntimeArgs("--hostname", "ghosts-client-1")
    .WithEnvironment("BASE_URL", "http://host.docker.internal:5000/api")
    .WithBindMount("../../configuration/clients/client-1/config", "/app/config", isReadOnly: false)
    .WithLifetime(ContainerLifetime.Persistent)
    .WaitFor(api);

var client2 = builder.AddDockerfile("ghosts-client-2", "../../", "src/Dockerfile-client-universal")
    .WithParentRelationship(ghostsClients)
    .WithExplicitStart()
    .WithContainerName("ghosts-client-2")
    // A real hostname, so the client reports "ghosts-client-2" and can be bound to a manifest host by name.
    .WithContainerRuntimeArgs("--hostname", "ghosts-client-2")
    .WithEnvironment("BASE_URL", "http://host.docker.internal:5000/api")
    .WithBindMount("../../configuration/clients/client-2/config", "/app/config", isReadOnly: false)
    .WithLifetime(ContainerLifetime.Persistent)
    .WaitFor(api);

var client3 = builder.AddDockerfile("ghosts-client-3", "../../", "src/Dockerfile-client-universal")
    .WithParentRelationship(ghostsClients)
    .WithExplicitStart()
    .WithContainerName("ghosts-client-3")
    // A real hostname, so the client reports "ghosts-client-3" and can be bound to a manifest host by name.
    .WithContainerRuntimeArgs("--hostname", "ghosts-client-3")
    .WithEnvironment("BASE_URL", "http://host.docker.internal:5000/api")
    .WithBindMount("../../configuration/clients/client-3/config", "/app/config", isReadOnly: false)
    .WithLifetime(ContainerLifetime.Persistent)
    .WaitFor(api);

var frontend = builder.AddJavaScriptApp("frontend", "../Ghosts.Frontend", "start")
    .WaitFor(api)
    .WithEnvironment("PORT", "4222")
    .WithHttpEndpoint(port: 4222, name: "frontend-http", isProxied: false)
    .WithExternalHttpEndpoints();

var docs = builder.AddExecutable("docs", "mkdocs", "../../", "serve", "--dev-addr=0.0.0.0:8000")
    .WithHttpEndpoint(port: 8000, name: "http", isProxied: false)
    .WithUrlForEndpoint("http", url =>
    {
        url.DisplayText = "GHOSTS Docs";
        url.Url = "http://localhost:8000/";
    });

builder.Build().Run();

/// <summary>A resource with no process of its own, used only to group others in the dashboard.</summary>
sealed class GroupResource(string name) : Resource(name);

static class GroupResourceExtensions
{
    public static IResourceBuilder<GroupResource> AddGroup(this IDistributedApplicationBuilder builder, string name, string description) =>
        builder.AddResource(new GroupResource(name))
            .WithInitialState(new CustomResourceSnapshot
            {
                ResourceType = "Group",
                CreationTimeStamp = DateTime.UtcNow,
                State = "Group",
                Properties = [new(CustomResourceKnownProperties.Source, description)]
            })
            .ExcludeFromManifest();
}
