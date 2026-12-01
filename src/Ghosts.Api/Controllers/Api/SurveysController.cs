// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ghosts.Api.Infrastructure.Services;
using Ghosts.Domain.Messages.MesssagesForServer;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Ghosts.Api.Infrastructure.Auth;

namespace Ghosts.Api.Controllers.Api
{
    [Produces("application/json")]
    [Route("api/[controller]")]
    public class SurveysController(ISurveyService surveyService) : Controller
    {
        private readonly ISurveyService _surveyService = surveyService;

        [ProducesResponseType(typeof(Survey), 200)]
        [SwaggerOperation("SurveysGetLatestByMachineId")]
        [Permission(Permission.ViewMachines)]
        [HttpGet("surveys/{machineId}")]
        public async Task<IActionResult> Survey([FromRoute] Guid machineId, CancellationToken ct)
        {
            return Ok(await _surveyService.GetLatestAsync(machineId, ct));
        }

        [ProducesResponseType(typeof(IEnumerable<Survey>), 200)]
        [SwaggerOperation("SurveysGetAllByMachineId")]
        [Permission(Permission.ViewMachines)]
        [HttpGet("surveys/{machineId}/all")]
        public async Task<IActionResult> SurveyAll([FromRoute] Guid machineId, CancellationToken ct)
        {
            return Ok(await _surveyService.GetAllAsync(machineId, ct));
        }
    }
}
