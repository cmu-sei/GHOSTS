// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Api.Infrastructure.Models;
using Microsoft.EntityFrameworkCore;
using NLog;

namespace Ghosts.Api.Infrastructure.Services
{
    /// <summary>
    /// The scenarios GHOSTS holds, to list, run and delete. Scenarios are built in Mission Control now; GHOSTS no longer
    /// authors them.
    /// </summary>
    public interface IScenarioService
    {
        Task<List<Scenario>> GetAllAsync(CancellationToken ct);
        Task<Scenario> GetByIdAsync(int id, CancellationToken ct);
        Task DeleteAsync(int id, CancellationToken ct);
    }

    public class ScenarioService(ApplicationDbContext context) : IScenarioService
    {
        private static readonly Logger _log = LogManager.GetCurrentClassLogger();
        private readonly ApplicationDbContext _context = context;

        public async Task<List<Scenario>> GetAllAsync(CancellationToken ct)
        {
            return await _context.Scenarios
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.Nations)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.ThreatActors)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.Injects)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.UserPools)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.WorkflowBindings)
                .Include(s => s.TechnicalEnvironment)
                    .ThenInclude(te => te.Vulnerabilities)
                .Include(s => s.GameMechanics)
                .Include(s => s.ScenarioTimeline)
                    .ThenInclude(t => t.ScenarioTimelineEvents)
                .OrderByDescending(s => s.UpdatedAt)
                .ToListAsync(ct);
        }

        public async Task<Scenario> GetByIdAsync(int id, CancellationToken ct)
        {
            var scenario = await _context.Scenarios
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.Nations)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.ThreatActors)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.Injects)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.UserPools)
                .Include(s => s.ScenarioParameters)
                    .ThenInclude(sp => sp.WorkflowBindings)
                .Include(s => s.TechnicalEnvironment)
                    .ThenInclude(te => te.Vulnerabilities)
                .Include(s => s.GameMechanics)
                .Include(s => s.ScenarioTimeline)
                    .ThenInclude(t => t.ScenarioTimelineEvents)
                .FirstOrDefaultAsync(s => s.Id == id, ct);

            if (scenario == null)
            {
                _log.Error($"Scenario not found: {id}");
                throw new InvalidOperationException("Scenario not found");
            }

            return scenario;
        }

        public async Task DeleteAsync(int id, CancellationToken ct)
        {
            var scenario = await _context.Scenarios.FindAsync(id);
            if (scenario == null)
            {
                _log.Error($"Scenario not found: {id}");
                throw new InvalidOperationException("Scenario not found");
            }

            _context.Scenarios.Remove(scenario);

            var operation = await _context.SaveChangesAsync(ct);
            if (operation < 1)
            {
                _log.Error($"Could not delete scenario: {operation}");
                throw new InvalidOperationException("Could not delete Scenario");
            }

            _log.Info($"Deleted scenario: {id}");
        }
    }
}
