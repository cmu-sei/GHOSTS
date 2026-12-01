// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

namespace Ghosts.Api.Infrastructure
{
    /// <summary>
    /// The root path GHOSTS runs under (PathBase, e.g. /ghosts), so several apps can share one host. Empty means /.
    /// "ghosts", "/ghosts" and "/ghosts/" are the same. See docs/core/api.md, "Running under a path".
    /// </summary>
    public static class PathBase
    {
        public const string Setting = "PathBase";

        public static string Normalize(string value)
        {
            var trimmed = (value ?? "").Trim().Trim('/');
            return trimmed.Length == 0 ? "" : "/" + trimmed;
        }
    }
}
