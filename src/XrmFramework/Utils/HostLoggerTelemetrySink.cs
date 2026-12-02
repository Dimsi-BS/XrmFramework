// Copyright (c) Christophe Gondouin (CGO Conseils). All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

#if CORE_PROJECT

using System;
using HostLogLevel = Microsoft.Extensions.Logging.LogLevel;
using HostLogger = Microsoft.Extensions.Logging.ILogger;
using Microsoft.Extensions.Logging;

// Part of the framework runtime layer, which is not nullable-annotated. Stated explicitly
// because these sources are also compiled into nullable-enabled projects.
#nullable disable

namespace XrmFramework
{
    /// <summary>
    /// Writes to the host's <see cref="HostLogger"/>, the counterpart of
    /// <c>PluginTelemetrySink</c> for the hosts that run outside the Dataverse sandbox: an Azure
    /// Function, or any console application built on a generic host. The host decides where the
    /// entries end up — for a Function, the Application Insights resource its own instrumentation
    /// already reports to.
    /// Wired by <c>AddXrmFramework</c> when the <c>UseHostLogging</c> option is set.
    /// </summary>
    internal sealed class HostLoggerTelemetrySink(HostLogger logger) : ITelemetrySink
    {
        /// <summary>
        /// Messages reaching this sink are already formatted; a fixed structured template keeps a
        /// message holding braces from breaking the call.
        /// </summary>
        private const string MessageTemplate = "{Message}";

        public bool IsEnabled(XrmLogLevel level)
        {
            if (level == XrmLogLevel.None)
            {
                return false;
            }

            try
            {
                return logger.IsEnabled(Map(level));
            }
            catch (Exception)
            {
                // A failing telemetry channel must never fail the caller.
                return false;
            }
        }

        public void Write(XrmLogLevel level, string message, Exception exception = null)
        {
            try
            {
                if (exception == null)
                {
                    logger.Log(Map(level), MessageTemplate, message);
                }
                else
                {
                    logger.Log(Map(level), exception, MessageTemplate, message);
                }
            }
            catch (Exception)
            {
                // A failing telemetry channel must never fail the caller.
            }
        }

        public IDisposable BeginScope(string name)
        {
            try
            {
                return logger.BeginScope(name) ?? NullTelemetrySink.Instance.BeginScope(name);
            }
            catch (Exception)
            {
                return NullTelemetrySink.Instance.BeginScope(name);
            }
        }

        private static HostLogLevel Map(XrmLogLevel level) => (HostLogLevel)(int)level;
    }
}

#endif
