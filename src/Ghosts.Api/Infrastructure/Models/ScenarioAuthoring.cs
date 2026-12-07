// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

namespace Ghosts.Api.Infrastructure.Models;

/// <summary>
/// The ScenarioAuthoring section of appsettings.json: the Bedrock model GHOSTS asks when matching Chronicle's planned
/// events to workflows and drafting new ones. The section keeps its old name so existing settings still apply.
/// </summary>
public class ScenarioAuthoringOptions
{
    public string Region { get; set; } = "us-east-1";

    /// <summary>The model's id. Empty: no model is asked.</summary>
    public string Model { get; set; } = string.Empty;

    public int RequestTimeoutSeconds { get; set; } = 300;
}
