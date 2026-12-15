// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Xunit;

namespace Ghosts.Client.Universal.Tests;

/// <summary>
/// Tests that add a target to NLog's shared TIMELINE configuration run one at a time:
/// one test replacing LogManager.Configuration while another logs can lose the other's lines.
/// </summary>
[CollectionDefinition("TIMELINE log", DisableParallelization = true)]
public class TimelineLogCollection { }
