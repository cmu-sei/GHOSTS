// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.SignalR;
using NLog;

namespace Ghosts.Api.Hubs;

public class ExecutionHub : Hub
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();
    private static readonly ConnectionMapping<string> _connections = new();
    private readonly ScenarioAccess _access;

    public ExecutionHub(ScenarioAccess access)
    {
        _access = access;
    }

    /// <summary>A connection follows one execution (?executionId=), and needs to be able to see it.</summary>
    public override async Task OnConnectedAsync()
    {
        var executionId = Context.GetHttpContext()?.Request.Query["executionId"].ToString() ?? "all";
        if (!int.TryParse(executionId, out var id)
            ? !Permissions.IsAdministrator(Context.User) && !Permissions.IsRangeOperator(Context.User)
            : await _access.CheckExecutionAsync(Context.User, id, ScenarioRight.ViewExecutions) != AccessResult.Allowed)
            throw new HubException("You can't follow this execution.");
        _connections.Add(executionId, Context.ConnectionId);
        _log.Debug($"Execution client connected: {Context.ConnectionId} for execution {executionId}");
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception exception)
    {
        var executionId = Context.GetHttpContext()?.Request.Query["executionId"].ToString() ?? "all";
        _connections.Remove(executionId, Context.ConnectionId);
        _log.Debug($"Execution client disconnected: {Context.ConnectionId}");
        return base.OnDisconnectedAsync(exception);
    }

    public static ConnectionMapping<string> GetConnections()
    {
        return _connections;
    }
}
