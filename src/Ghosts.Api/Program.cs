// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ghosts.Api.Hubs;
using Ghosts.Api.Infrastructure;
using Ghosts.Api.Infrastructure.Animations;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Extensions;
using Ghosts.Api.Infrastructure.Filters;
using Ghosts.Api.Infrastructure.Formatters;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Ghosts.Api.Infrastructure.Terrain;
using Ghosts.Api.Infrastructure.Services.ClientServices;
using Ghosts.Domain.Code;
using Ghosts.Domain.Code.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Newtonsoft.Json.Converters;
using NLog;
using Swashbuckle.AspNetCore.Filters;

namespace Ghosts.Api;

public class Program
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    public const int ApiVersion = 9;

    public static ApplicationSettings ApplicationSettings { get; set; }

    public static void Main(string[] args)
    {
        Console.WriteLine(ApplicationDetails.Header);

        var msg = $"GHOSTS API {ApplicationDetails.Version} ({ApplicationDetails.VersionFile}) coming online...";
        Console.WriteLine(msg);
        _log.Info(msg);

        LoadDotEnv();

        BuildApp(args).Run();
    }

    /// <summary>
    /// The API, built and ready to run: services, database, middleware and endpoints. Main runs it; the tests' host
    /// (WebApplicationFactory) builds it the same way and swaps the database and background services.
    /// </summary>
    public static WebApplication BuildApp(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ApiDetails.LoadConfiguration(builder.Configuration);
        var pathBase = Infrastructure.PathBase.Normalize(builder.Configuration[Infrastructure.PathBase.Setting]);

        // Set Npgsql legacy timestamp behavior
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

        // Configure DbContext
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseNpgsql(
                builder.Configuration.GetConnectionString("DefaultConnection"),
                npgsqlOptions =>
                {
                    npgsqlOptions.ConfigureDataSource(dataSourceBuilder =>
                    {
                        var serializerOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
                        {
                            NumberHandling = JsonNumberHandling.AllowReadingFromString
                        };
                        serializerOptions.Converters.Add(new JsonStringEnumConverter());
                        dataSourceBuilder.ConfigureJsonOptions(serializerOptions);
                        dataSourceBuilder.EnableDynamicJson();
                    });
                    npgsqlOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                }
            );
        });

        // Configure services
        builder.Services.TryAddTransient<IHttpContextAccessor, HttpContextAccessor>();
        builder.Services.AddCors(options => options.UseConfiguredCors(builder.Configuration.GetSection("CorsPolicy")));

        // Authorization:Mode (None, Local or Keycloak), API keys, and every endpoint needing a caller unless it says otherwise
        // DataProtection:KeysPath keeps the keys that sign session cookies on disk (the container image sets it to a
        // volume), so sign-ins survive a restart and are shared by every replica that mounts it.
        if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
            builder.Services.AddDataProtection().PersistKeysToFileSystem(new System.IO.DirectoryInfo(keysPath));

        var login = builder.AddLogin();

        // Configure Swagger
        builder.Services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc($"v{ApiVersion}", new OpenApiInfo
            {
                Version = $"v{ApiVersion}",
                Title = "GHOSTS API",
                Description = $"GHOSTS API v{ApiVersion} - Assembly: {ApplicationDetails.Version} ({ApplicationDetails.VersionFile})",
                Contact = new OpenApiContact
                {
                    Name = "Dustin Updyke",
                    Email = "ddupdyke [*at*] sei.cmu.edu",
                    Url = new Uri("https://sei.cmu.edu")
                },
                License = new OpenApiLicense
                {
                    Name =
                        "Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms"
                }
            });

            // Set the comments path for the Swagger JSON and UI.
            var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            c.DocumentFilter<CustomDocumentFilter>();
            c.IncludeXmlComments(xmlPath);
            c.ExampleFilters();
            if (login.ParsedMode == AuthMode.Keycloak)
                c.AddKeycloakSecurity(login);
        });
        builder.Services.AddSwaggerGenNewtonsoftSupport();
        builder.Services.AddSwaggerExamplesFromAssemblies(Assembly.GetEntryAssembly());

        // Add application services
        builder.Services.AddScoped<IMachineService, MachineService>();
        builder.Services.AddScoped<IMachineGroupService, MachineGroupService>();
        builder.Services.AddScoped<IMachineUpdateService, MachineUpdateService>();
        builder.Services.AddScoped<ITimelineService, TimelineService>();
        builder.Services.AddScoped<IMachineTimelinesService, MachineTimelinesService>();
        builder.Services.AddScoped<ITrackableService, TrackableService>();
        builder.Services.AddScoped<ISurveyService, SurveyService>();
        builder.Services.AddScoped<INpcService, NpcService>();
        builder.Services.AddScoped<INpcChatService, NpcChatService>();
        builder.Services.AddScoped<IScenarioService, ScenarioService>();
        builder.Services.AddScoped<IObjectiveService, ObjectiveService>();
        builder.Services.AddScoped<DbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
        builder.Services.AddScoped<IExecutionService, ExecutionService>();
        builder.Services.AddScoped<IExecutionDispatcher, ExecutionDispatcher>();
        builder.Services.AddScoped<IExecutionStateService, ExecutionStateService>();
        builder.Services.AddScoped<IExecutionBindingService, ExecutionBindingService>();
        builder.Services.AddSingleton<WorkflowCatalog>();

        // Terrain provider (GraySpace Terrain API 1.3.0). Unset by default; the Aspire AppHost points BaseUrl at GHOSTS's own simulator (/stubs/grayspace).
        builder.Services.Configure<TerrainProviderOptions>(builder.Configuration.GetSection(TerrainProviderOptions.Section));
        builder.Services.AddHttpClient<IGraySpace, GraySpaceClient>();
        builder.Services.AddSingleton(sp => new GraySpaceSimulator(() => DateTime.UtcNow,
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TerrainProviderOptions>>().Value.StubBuildSeconds));
        builder.Services.AddScoped<ITerrainService>(sp => new TerrainService(sp.GetRequiredService<DbContext>(), sp.GetRequiredService<IGraySpace>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TerrainProviderOptions>>()));
        builder.Services.AddHostedService<TerrainStatusPoller>();
        builder.Services.AddSingleton<GraySpaceEventHandler>();
        builder.Services.AddHostedService<GraySpaceEventsRelay>();
        builder.Services.AddScoped<IExecutionMapService, ExecutionMapService>();

        // The Chronicle link: off unless Chronicle:Url is set (see Infrastructure/Chronicle)
        builder.Services.Configure<Infrastructure.Chronicle.ChronicleOptions>(builder.Configuration.GetSection(Infrastructure.Chronicle.ChronicleOptions.Section));
        builder.Services.AddHttpClient<Infrastructure.Chronicle.ChronicleClient>(c => c.Timeout = System.Threading.Timeout.InfiniteTimeSpan);
        builder.Services.AddScoped<Infrastructure.Chronicle.ChronicleExecutions>();
        builder.Services.AddScoped<Infrastructure.Chronicle.ChronicleResults>();
        builder.Services.AddScoped<Infrastructure.Chronicle.ChronicleMatching>();
        builder.Services.AddScoped<Infrastructure.Chronicle.WorkflowDrafts>();
        builder.Services.AddHttpClient<N8nClient>();
        builder.Services.AddHostedService<Infrastructure.Chronicle.ChronicleLink>();

        // Scenario Builder services
        builder.Services.AddScoped<IScenarioSourceService, ScenarioSourceService>();
        builder.Services.AddScoped<IScenarioGraphService, ScenarioGraphService>();
        builder.Services.AddScoped<IScenarioExtractionService, ScenarioExtractionService>();
        builder.Services.AddSingleton<ScenarioExtractionRunner>(); // J9: extraction runs when a source is added
        builder.Services.AddScoped<IScenarioEnrichmentService, ScenarioEnrichmentService>();
        builder.Services.AddScoped<IScenarioCompilerService, ScenarioCompilerService>();
        builder.Services.AddScoped<IEvidenceProcessor, EvidenceProcessorService>();
        builder.Services.AddScoped<Ghosts.Api.Infrastructure.ScenarioDocuments.IScenarioDryRunService,
            Ghosts.Api.Infrastructure.ScenarioDocuments.ScenarioDryRunService>();

        // Scenario authoring: the agent loop, its model, and its configuration
        builder.Services.Configure<Ghosts.Api.Infrastructure.Models.ScenarioAuthoringOptions>(
            builder.Configuration.GetSection("ScenarioAuthoring"));
        builder.Services.AddScoped<IAuthoringModel, BedrockAuthoringModel>();
        builder.Services.AddScoped<IScenarioAuthoringService, ScenarioAuthoringService>();
        builder.Services.AddSingleton<IAuthoringProgress, HubAuthoringProgress>();
        builder.Services.AddSingleton<ScenarioAuthoringRunner>();

        // The signed-in user, for drafts and publishing, and the filter that hides drafts
        builder.Services.AddScoped<Ghosts.Api.Infrastructure.CurrentUser>();

        builder.Services.AddScoped<IClientResultsService, ClientResultsService>();
        builder.Services.AddScoped<IClientIdService, ClientIdService>();
        builder.Services.AddScoped<IClientSurveyService, ClientSurveyService>();
        builder.Services.AddScoped<IClientTimelineService, ClientTimelineService>();
        builder.Services.AddScoped<IClientUpdateService, ClientUpdateService>();
        builder.Services.AddScoped<IClientHubService, ClientHubService>();

        builder.Services.AddScoped<MachineUpdateExample>();
        builder.Services.AddSwaggerExamplesFromAssemblyOf<MachineUpdateExample>();

        // HTTP client factory
        builder.Services.AddHttpClient();

        // Background services
        builder.Services.AddSingleton<IBackgroundQueue, BackgroundQueue>();
        builder.Services.AddSingleton<IHostedService, QueueSyncService>();
        builder.Services.AddSingleton<IManageableHostedService, AnimationsManager>();
        builder.Services.AddHostedService<ExecutionWorkflowScheduler>();

        // Configure controllers with JSON serialization and custom formatters
        builder.Services.AddControllers(options => { options.OutputFormatters.Add(new MarkdownOutputFormatter()); })
            .AddJsonOptions(options =>
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .AddNewtonsoftJson(options =>
            {
                options.SerializerSettings.Converters.Add(new TimeSpanConverter());
                options.SerializerSettings.Converters.Add(new StringEnumConverter());
                options.SerializerSettings.ReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore;
            });

        // Add SignalR
        builder.Services.AddSignalR();

        // Configure routing
        builder.Services.AddRouting(options => options.LowercaseUrls = true);

        var app = builder.Build();

        // Initialize database. Its DDL needs PostgreSQL; the tests' in-memory database is built by EnsureCreated alone.
        using (var scope = app.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            try
            {
                var context = services.GetRequiredService<ApplicationDbContext>();
                var dbInitializerLogger = services.GetRequiredService<ILogger<DbInitializer>>();

                if (context.Database.IsRelational())
                    DbInitializer.Initialize(context, dbInitializerLogger, services).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException ex)
            {
                _log.Fatal(ex, "An invalid operation occurred while seeding the GHOSTS database");
            }
            catch (DbUpdateException ex)
            {
                _log.Fatal(ex, "A database update error occurred while seeding the GHOSTS database");
            }
            catch (IOException ex)
            {
                _log.Fatal(ex, "An I/O error occurred while seeding the GHOSTS database");
            }

            // Each scenario's author becomes its Owner the first time this version starts (idempotent)
            ScenarioAccess.BackfillOwnersAsync(services.GetRequiredService<ApplicationDbContext>()).GetAwaiter().GetResult();

            // Local mode's first administrator; without one to create, startup stops here
            if (login.ParsedMode == AuthMode.Local)
                services.GetRequiredService<LocalUsers>().EnsureAdminAsync().GetAwaiter().GetResult();
        }

        // PathBase (e.g. /ghosts) comes first: every route, the hubs, Swagger and the sign-in callbacks sit under it.
        // A request outside it still works, so health checks and clients that knew / keep working while they move.
        if (pathBase.Length > 0)
            app.UsePathBase(pathBase);

        // Configure middleware pipeline
        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseWebSockets();   // the GraySpace simulator's /api/v1/events

        // Swagger is open in every mode: the description holds no data, and the MCP tool reads it
        // The document's server is the request's path base, so "Try it out" calls the API under it; the UI's document
        // address is relative to /swagger/, so it works under the path too
        app.UseSwagger(c => c.PreSerializeFilters.Add((document, request) =>
        {
            if (request.PathBase.HasValue)
                document.Servers = [new OpenApiServer { Url = request.PathBase.Value }];
        }));
        app.UseSwaggerUI(c =>
        {
            c.SwaggerEndpoint($"v{ApiVersion}/swagger.json", $"GHOSTS API v{ApiVersion}");
            if (login.ParsedMode == AuthMode.Keycloak)
                c.UseKeycloakLogin(login);
        });

        app.UseRouting();
        app.UseCors("default");
        app.UseLogin();

        // Configure endpoints
        app.MapControllers();

        // NPC clients send no credentials, so their hub stays open; the UI's hubs need a signed-in user
        app.MapHub<ClientHub>("/clientHub").AllowAnonymous();
        app.MapHub<ClientHub>("/api/clientHub").AllowAnonymous();
        app.MapHub<ActivityHub>("/hubs/activities");
        app.MapHub<ActivityHub>("/api/hubs/activities");
        app.MapHub<ScenarioBuilderHub>("/hubs/scenarioBuilder");
        app.MapHub<ScenarioBuilderHub>("/api/hubs/scenarioBuilder");
        app.MapHub<ExecutionHub>("/hubs/execution");
        app.MapHub<ExecutionHub>("/api/hubs/execution");

        return app;
    }

    private static void LoadDotEnv()
    {
        var envFile = Path.Combine(AppContext.BaseDirectory, ".env");
        if (!File.Exists(envFile))
            envFile = Path.Combine(Directory.GetCurrentDirectory(), ".env");
        if (!File.Exists(envFile))
            return;

        foreach (var line in File.ReadAllLines(envFile))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;

            var idx = trimmed.IndexOf('=');
            if (idx <= 0)
                continue;

            var key = trimmed[..idx].Trim();
            var value = trimmed[(idx + 1)..].Trim().Trim('"').Trim('\'');

            // Only set if not already present — real env vars take precedence
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }

        _log.Info("Loaded environment variables from .env file");
    }
}
