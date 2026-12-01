// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Ghosts.Api.Tests;

/// <summary>The classes that start the API host run one at a time: each start runs Program.Main.</summary>
[CollectionDefinition(GhostsApi.Collection, DisableParallelization = true)]
public sealed class GhostsApiCollection;

/// <summary>The API with these settings, an in-memory database of its own and no background services.</summary>
internal sealed class GhostsApi(Dictionary<string, string?> settings, Action<IServiceCollection>? services = null, string? database = null)
    : WebApplicationFactory<Program>
{
    public const string Collection = "GHOSTS API host";

    /// <summary>The in-memory database's name: TestDb.Named(Database) reaches it, before the host starts too.</summary>
    public string Database { get; } = database ?? $"api-{Guid.NewGuid()}";

    public ApplicationDbContext Db() => TestDb.Named(Database);

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);
        builder.ConfigureTestServices(s =>
        {
            foreach (var d in s.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                s.Remove(d);
            foreach (var d in s.Where(d => d.ServiceType == typeof(ApplicationDbContext) || d.ServiceType == typeof(DbContextOptions)
                         || d.ServiceType.GenericTypeArguments.Contains(typeof(ApplicationDbContext))).ToList())
                s.Remove(d);
            s.AddScoped(_ => TestDb.Named(Database));
            services?.Invoke(s);
        });
    }
}
