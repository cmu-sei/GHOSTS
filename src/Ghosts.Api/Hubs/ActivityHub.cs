// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.SignalR;

namespace Ghosts.Api.Hubs;

public class ActivityHub : Hub
{
    private static readonly ConnectionMapping<string> _connections = new();

    /// <summary>The live NPC activity feed needs NPC read.</summary>
    public override Task OnConnectedAsync()
    {
        if (!Permissions.Has(Context.User, Permission.ViewNpcs))
            throw new HubException("You can't follow NPC activity.");
        _connections.Add("1", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception exception)
    {
        _connections.Remove("1", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
