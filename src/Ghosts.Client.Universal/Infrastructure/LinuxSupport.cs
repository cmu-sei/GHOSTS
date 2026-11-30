// Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.

using System;
using System.Diagnostics;
using System.Threading;
using NLog;

namespace Ghosts.Client.Universal.Infrastructure
{
    public class LinuxSupport
    {
        public static Logger Log;


        public LinuxSupport(Logger aLog)
        {
            Log = aLog;
        }

    }
}
