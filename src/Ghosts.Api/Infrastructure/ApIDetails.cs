// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using Ghosts.Api.Infrastructure.Models;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Ghosts.Api.Infrastructure
{
    public static class ApiDetails
    {
        [JsonConverter(typeof(StringEnumConverter))]
        public enum Roles
        {
            Admin = 0
        }

        /// <summary>ApplicationSettings, from the host's configuration (appsettings.json and the environment).</summary>
        public static void LoadConfiguration(IConfiguration config)
        {
            var appConfig = new ApplicationSettings();
            config.GetSection("ApplicationSettings").Bind(appConfig);

            Program.ApplicationSettings = appConfig;
        }
    }
}
