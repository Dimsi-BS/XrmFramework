using System;
using System.Reflection;

namespace XrmFramework
{
    public static class LoggerFactory
    {
        public static ILogger GetLogger(IServiceContext context, LogMethod logMethod)
            => GetLogger(context, logMethod, NullTelemetrySink.Instance);

        public static ILogger GetLogger(IServiceContext context, LogMethod logMethod, ITelemetrySink telemetrySink)
            => GetLogger(context, logMethod, telemetrySink, null);

        /// <param name="context">Context the logger reports about.</param>
        /// <param name="logMethod">Tracing channel, written to whatever the level.</param>
        /// <param name="telemetrySink">Secondary channel, written to from <paramref name="minimumTelemetryLevel"/> up.</param>
        /// <param name="minimumTelemetryLevel">
        /// Minimum level written to <paramref name="telemetrySink"/>. A host that filters on its own
        /// — an Azure Function reading <c>host.json</c>, say — passes the level it wants the
        /// framework to stop filtering at, and it wins over <see cref="TelemetryOptionsAttribute"/>.
        /// Pass <c>null</c> to let that attribute decide, which is what the sandbox does.
        /// </param>
        public static ILogger GetLogger(IServiceContext context, LogMethod logMethod, ITelemetrySink telemetrySink, XrmLogLevel? minimumTelemetryLevel)
        {
            var assembly = typeof(LoggerFactory).Assembly;

            var loggerAttribute = assembly.GetCustomAttribute<LoggerClassAttribute>();

            var loggerType = typeof(DefaultLogHelper);

            if (loggerAttribute != null)
            {
                loggerType = loggerAttribute.LoggerClassType;
            }

            var logger = (ILogger)Activator.CreateInstance(loggerType, new object[] {context.AdminOrganizationService, context, logMethod});

            if (logger is not DefaultLogHelper defaultLogHelper)
            {
                return logger;
            }

            defaultLogHelper.TelemetrySink = telemetrySink ?? NullTelemetrySink.Instance;

            var level = minimumTelemetryLevel
                        ?? assembly.GetCustomAttribute<TelemetryOptionsAttribute>()?.MinimumLevel;

            if (level.HasValue)
            {
                defaultLogHelper.MinimumTelemetryLevel = level.Value;
            }

            return logger;
        }
    }
}
