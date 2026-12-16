// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Collections.Generic;

namespace Ghosts.Domain.Code.Helpers
{
    public static class DictionaryExtensions
    {
        public static bool ContainsKeyWithOption(this Dictionary<string, object> options, string key, string value)
        {
            // a JSON true arrives as a bool, whose ToString() is "True"
            return options.ContainsKey(key) && string.Equals(options[key]?.ToString(), value, StringComparison.OrdinalIgnoreCase);
        }
    }
}
