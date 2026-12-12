// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Linq;
using System.Reflection;
using Ghosts.Api.Infrastructure.Data;
using Ghosts.Domain.Code;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NLog;
using Swashbuckle.AspNetCore.Annotations;

namespace Ghosts.Api.Controllers.Api
{
    [Route("server")]
    [AllowAnonymous] // open in every mode: see docs/core/authentication.md
    public class ServerStatusController(ApplicationDbContext context) : ControllerBase
    {
        private static readonly Logger _log = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// API Home, often used to verify API is working correctly
        /// </summary>
        /// <returns>
        /// Basic check information including version number,
        /// and a simple database connection counting machines and groups
        /// </returns>
        [Produces("application/json")]
        [ResponseCache(Duration = 60)]
        [SwaggerOperation("ServerStatus")]
        [HttpGet]
        public IActionResult Test()
        {
            var status = new Status
            {
                Version = ApplicationDetails.Version,
                VersionFile = ApplicationDetails.VersionFile,
                VersionEnvironment = Environment.Version.ToString(),
                Commit = Commit,
                Created = DateTime.UtcNow
            };

            try
            {
                status.Machines = context.Machines.Count();
                status.Groups = context.Groups.Count();
                status.Npcs = context.Npcs.Count();
            }
            catch (Exception e)
            {
                _log.Error(e, "An error occurred while counting database entities.");
                return StatusCode(500, "Internal server error");
            }

            return new JsonResult(status);
        }

        // The commit this build was made from, seven characters: the image's commit build argument (COMMIT), or what
        // the SDK reads from git on a development build ("<version>+<commit>"). Null when neither says.
        private static readonly string Commit = Short(Environment.GetEnvironmentVariable("COMMIT"))
            ?? Short(typeof(ServerStatusController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+').Skip(1).FirstOrDefault());

        private static string Short(string commit) => string.IsNullOrWhiteSpace(commit) ? null : commit.Trim()[..Math.Min(7, commit.Trim().Length)];

        public class Status
        {
            public string Version { get; set; }
            public string VersionFile { get; set; }
            public string VersionEnvironment { get; set; }
            public string Commit { get; set; }
            public int Machines { get; set; }
            public int Groups { get; set; }
            public int Npcs { get; set; }
            public DateTime Created { get; set; }
        }
    }
}
