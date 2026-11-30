using Ghosts.Pandora.Hubs;
using Ghosts.Pandora.Infrastructure;
using Ghosts.Pandora.Infrastructure.Content;
using Ghosts.Pandora.Infrastructure.Middleware;
using Ghosts.Pandora.Infrastructure.Services;
using Ghosts.Pandora.Infrastructure.Startup.Extensions;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// appsettings.json, appsettings.{Environment}.json, environment variables and the command line
var configuration = new ApplicationConfiguration();
builder.Configuration.GetSection("ApplicationConfiguration").Bind(configuration);

// Override configuration from environment variables
var modeTypeEnv = Environment.GetEnvironmentVariable("MODE_TYPE");
if (!string.IsNullOrEmpty(modeTypeEnv))
{
    configuration.Mode.Type = modeTypeEnv;
}

var defaultThemeEnv = Environment.GetEnvironmentVariable("DEFAULT_THEME");
if (!string.IsNullOrEmpty(defaultThemeEnv))
{
    configuration.Mode.DefaultTheme = defaultThemeEnv;
}

var siteTypeEnv = Environment.GetEnvironmentVariable("SITE_TYPE");
if (!string.IsNullOrEmpty(siteTypeEnv))
{
    configuration.Mode.SiteType = siteTypeEnv;
}

var siteNameEnv = Environment.GetEnvironmentVariable("SITE_NAME");
if (!string.IsNullOrEmpty(siteNameEnv))
{
    configuration.Mode.SiteName = siteNameEnv;
}

var articleCountEnv = Environment.GetEnvironmentVariable("ARTICLE_COUNT");
if (!string.IsNullOrEmpty(articleCountEnv) && int.TryParse(articleCountEnv, out var articleCount))
{
    configuration.Mode.ArticleCount = articleCount;
}

var ghostsApiUrl = Environment.GetEnvironmentVariable("GHOSTS_API_URL");
if (!string.IsNullOrEmpty(ghostsApiUrl))
{
    configuration.Ghosts.ApiUrl = ghostsApiUrl;
}

builder.Services.AddSingleton(configuration);

// Configure database provider
var databaseProvider = builder.Configuration.GetValue<string>("Database:Provider") ?? "SQLite";

// Override from environment variables
var dbProviderEnv = Environment.GetEnvironmentVariable("DATABASE_PROVIDER");
if (!string.IsNullOrEmpty(dbProviderEnv))
{
    databaseProvider = dbProviderEnv;
}

var connectionString = databaseProvider.ToUpper() switch
{
    "POSTGRESQL" => builder.Configuration.GetConnectionString("PostgreSQL"),
    "SQLITE" => builder.Configuration.GetConnectionString("DefaultConnection"),
    _ => builder.Configuration.GetConnectionString("DefaultConnection")
};

var connectionStringEnv = Environment.GetEnvironmentVariable("CONNECTION_STRING");
if (!string.IsNullOrEmpty(connectionStringEnv))
{
    connectionString = connectionStringEnv;
}

builder.Services.AddDbContext<DataContext>(options =>
{
    switch (databaseProvider.ToUpper())
    {
        case "POSTGRESQL":
            options.UseNpgsql(connectionString);
            break;
        case "SQLITE":
        default:
            // Ensure directory exists for SQLite
            var dbPath = connectionString?.Replace("Data Source=", "");
            if (!string.IsNullOrEmpty(dbPath))
            {
                var directory = Path.GetDirectoryName(Path.Combine(AppContext.BaseDirectory, dbPath));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            options.UseSqlite($"Data Source={Path.Combine(AppContext.BaseDirectory, dbPath ?? "db/pandora.db")}");
            break;
    }
});

#pragma warning disable ASPDEPR003 // Razor runtime compilation is obsolete
builder.Services
    .AddControllersWithViews()
    .AddRazorRuntimeCompilation()
    .AddRazorOptions(opts =>
    {
        opts.ViewLocationExpanders.Add(new ThemeViewLocationExpander());
    });
#pragma warning restore ASPDEPR003

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwagger();

builder.Services.AddSignalR();
builder.Services.AddHostedService<CleanupService>();

builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IThemeService, ThemeService>();
builder.Services.AddScoped<IPostService, PostService>();
builder.Services.AddScoped<IDirectMessageService, DirectMessageService>();
builder.Services.AddScoped<IFollowService, FollowService>();
builder.Services.AddScoped<IGhostsService, GhostsService>();
builder.Services.AddScoped<ILawEnforcementPortalService, LawEnforcementPortalService>();

// Pandora content generation services
builder.Services.AddScoped<IPdfGenerationService, PdfGenerationService>();
builder.Services.AddScoped<IOfficeDocumentGenerationService, OfficeDocumentGenerationService>();
builder.Services.AddScoped<IImageGenerationService, ImageGenerationService>();
builder.Services.AddScoped<IDataFormatGenerationService, DataFormatGenerationService>();
builder.Services.AddScoped<IArchiveGenerationService, ArchiveGenerationService>();
builder.Services.AddScoped<IVideoGenerationService, VideoGenerationService>();
builder.Services.AddScoped<IAudioGenerationService, AudioGenerationService>();
builder.Services.AddScoped<IBinaryGenerationService, BinaryGenerationService>();
builder.Services.AddSingleton<IWebsiteGenerationService, WebsiteGenerationService>();
builder.Services.AddSingleton<ContentManager>();
builder.Services.AddSingleton(sp => World.Load(configuration.World, sp.GetRequiredService<ContentManager>().Root,
    sp.GetRequiredService<ILogger<World>>()));
builder.Services.AddSingleton<DocumentComposer>();
builder.Services.AddSingleton<SocialPresentation>();

builder.Services.AddSingleton(_ =>
    LoggerFactory
        .Create(config => config.AddConsole())
        .CreateLogger("Program"));

var app = builder.Build();

app.UseStaticFiles();

app.UseSwagger();
app.UseSwaggerUI();

// Pandora file extension middleware - must be before routing
app.UsePandoraFileExtensionMiddleware();

app.UseRouting();
app.UseAuthorization();

// Map Pandora routes with higher priority (order: 0)
app.MapControllers();

// Map default route with lower priority (order: 1)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapHub<PostsHub>("/hubs/posts");

var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogInformation(ApplicationDetails.Header);
logger.LogInformation(
    "GHOSTS PANDORA {Version} ({VersionFile}) coming online...",
    ApplicationDetails.Version, ApplicationDetails.VersionFile
);
logger.LogInformation("This server is configured for '{Mode}' and to use the '{Theme}' theme", configuration.Mode.Type, configuration.Mode.DefaultTheme);
logger.LogInformation("Database Provider: {Provider}", databaseProvider);

var world = app.Services.GetRequiredService<World>();
logger.LogInformation("Generated content is about {Organization} ({Domain}), seed {Seed}, as of {ReferenceDate:yyyy-MM-dd}",
    world.OrganizationName, world.Domain, world.Seed, world.ReferenceDate);

app.Run();

// lets the integration tests host the app
public partial class Program;
