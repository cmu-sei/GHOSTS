// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Auth;
using Ghosts.Api.Infrastructure.Models;
using Ghosts.Api.Infrastructure.Services;
using Microsoft.AspNetCore.SignalR;
using NLog;

namespace Ghosts.Api.Hubs;

public class ScenarioBuilderHub : Hub
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    private static readonly ConnectionMapping<string> _connections = new();
    private readonly IScenarioService _scenarioService;
    private readonly ScenarioAccess _access;

    public ScenarioBuilderHub(IScenarioService scenarioService, ScenarioAccess access)
    {
        _scenarioService = scenarioService;
        _access = access;
    }

    /// <summary>A connection is for one scenario (?scenarioId=), and needs to be able to see it.</summary>
    public override async Task OnConnectedAsync()
    {
        var scenarioId = Context.GetHttpContext()?.Request.Query["scenarioId"].ToString() ?? "all";
        if (!int.TryParse(scenarioId, out var id)
            ? !Permissions.IsAdministrator(Context.User)
            : await _access.CheckScenarioAsync(Context.User, id, ScenarioRight.View) != AccessResult.Allowed)
            throw new HubException("You can't follow this scenario.");
        _connections.Add(scenarioId, Context.ConnectionId);
        _log.Debug($"ScenarioBuilder client connected: {Context.ConnectionId} for scenario {scenarioId}");
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception exception)
    {
        var scenarioId = Context.GetHttpContext()?.Request.Query["scenarioId"].ToString() ?? "all";
        _connections.Remove(scenarioId, Context.ConnectionId);
        _log.Debug($"ScenarioBuilder client disconnected: {Context.ConnectionId}");
        return base.OnDisconnectedAsync(exception);
    }

    public async Task UpdateScenario(int scenarioId, UpdateScenarioDto dto)
    {
        if (await _access.CheckScenarioAsync(Context.User, scenarioId, ScenarioRight.Edit) != AccessResult.Allowed)
        {
            await Clients.Caller.SendAsync("ScenarioSaveError", new { scenarioId, error = "Only the scenario's Owners and Editors can change it." });
            return;
        }
        try
        {
            await _scenarioService.UpdateAsync(scenarioId, dto, CancellationToken.None);
            await Clients.Caller.SendAsync("ScenarioSaved", new { scenarioId, timestamp = DateTime.UtcNow });

            // Notify other clients viewing the same scenario
            foreach (var connectionId in _connections.GetConnections(scenarioId.ToString()))
            {
                if (connectionId != Context.ConnectionId)
                {
                    await Clients.Client(connectionId).SendAsync("ScenarioUpdated", new { scenarioId, timestamp = DateTime.UtcNow });
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, $"Error updating scenario {scenarioId} via hub");
            await Clients.Caller.SendAsync("ScenarioSaveError", new { scenarioId, error = ex.Message });
        }
    }

    public static ConnectionMapping<string> GetConnections()
    {
        return _connections;
    }
}
