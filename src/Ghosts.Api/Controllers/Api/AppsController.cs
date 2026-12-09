// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System.Collections.Generic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Swashbuckle.AspNetCore.Annotations;

namespace Ghosts.Api.Controllers.Api
{
    /// <summary>One of the Ranger apps, for the top bar's switcher; unlinked without a URL.</summary>
    public record RangerApp
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string Url { get; init; }
    }

    /// <summary>
    /// The Ranger apps, for the top bar's switcher, as <c>Apps</c> in appsettings.json lists them.
    /// Open, as Mission Control's and Chronicle's are, so the switcher loads before sign-in.
    /// </summary>
    [Route("api/apps")]
    [AllowAnonymous] // open in every mode: see docs/core/authentication.md
    public class AppsController(IConfiguration config) : ControllerBase
    {
        [Produces("application/json")]
        [SwaggerOperation("AppsList")]
        [HttpGet]
        public ActionResult<IEnumerable<RangerApp>> List() => Ok(config.GetSection("Apps").Get<List<RangerApp>>() ?? []);
    }
}
