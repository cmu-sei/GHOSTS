// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Api;
using Ghosts.Api.Hubs;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Ghosts.Api.Tests;

/// <summary>
/// A new machine's first check-ins arrive together (its clientid request and its socket's SendId), each on its
/// own request and database context. They must end up on one record, not one each.
/// </summary>
public class MachineCheckInTests
{
    [Fact]
    public async Task Simultaneous_first_check_ins_from_one_machine_create_one_record()
    {
        Program.ApplicationSettings ??= new ApplicationSettings();
        var db = $"checkin-{Guid.NewGuid()}";

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await using var context = TestDb.Named(db);
            var service = new MachineService(context, new Mock<IHubContext<ActivityHub>>().Object, new Mock<INpcService>().Object);
            return (await service.FindOrCreate(CheckIn("ws1-01"), default)).Machine.Id;
        })));

        await using var check = TestDb.Named(db);
        Assert.Equal(1, await check.Machines.CountAsync(m => m.Name == "ws1-01"));
        Assert.Single(results.Distinct());
    }

    [Fact]
    public async Task Check_in_without_machine_headers_is_refused_and_stores_nothing()
    {
        Program.ApplicationSettings ??= new ApplicationSettings();
        await using var context = TestDb.Named($"checkin-{Guid.NewGuid()}");
        var service = new MachineService(context, new Mock<IHubContext<ActivityHub>>().Object, new Mock<INpcService>().Object);

        var response = await service.FindOrCreate(new DefaultHttpContext(), default);

        Assert.False(response.IsValid());
        Assert.Equal(0, await context.Machines.CountAsync());
    }

    [Fact]
    public async Task Check_in_with_only_an_id_is_refused_and_leaves_the_record_alone()
    {
        Program.ApplicationSettings ??= new ApplicationSettings();
        await using var context = TestDb.Named($"checkin-{Guid.NewGuid()}");
        var service = new MachineService(context, new Mock<IHubContext<ActivityHub>>().Object, new Mock<INpcService>().Object);
        var id = (await service.FindOrCreate(CheckIn("ws1-02"), default)).Machine.Id;
        var idOnly = new DefaultHttpContext();
        idOnly.Request.Headers["ghosts-id"] = id.ToString();

        var response = await service.FindOrCreate(idOnly, default);

        Assert.False(response.IsValid());
        var stored = await context.Machines.SingleAsync();
        Assert.Equal(("ws1-02", "ws1-02.int.example", "npc"), (stored.Name, stored.FQDN, stored.CurrentUsername));
    }

    private static HttpContext CheckIn(string name)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["ghosts-name"] = name;
        context.Request.Headers["ghosts-fqdn"] = $"{name}.int.example";
        context.Request.Headers["ghosts-host"] = name;
        context.Request.Headers["ghosts-resolvedhost"] = $"{name}.int.example";
        context.Request.Headers["ghosts-ip"] = "10.1.3.11";
        context.Request.Headers["ghosts-user"] = "npc";
        return context;
    }
}
