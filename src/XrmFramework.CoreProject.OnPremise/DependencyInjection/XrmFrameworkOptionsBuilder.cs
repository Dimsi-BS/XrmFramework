
#if PLUGIN || CORE_PROJECT

using Microsoft.Extensions.DependencyInjection;

namespace XrmFramework.DependencyInjection
{
    public interface IXrmFrameworkOptionBuilder
    {
        IXrmFrameworkOptionBuilder UseConnectionString(string connectionString);

        /// <summary>
        /// Routes the framework's logging — what services write, and the traces the generated
        /// <c>Logged&lt;IService&gt;</c> wrappers emit around every service call — to the host's
        /// <c>Microsoft.Extensions.Logging.ILogger</c>, with its levels, scopes and exceptions.
        /// In an Azure Function that is the logger already reporting to Application Insights.
        /// Without it a context traces to <see cref="System.Console.WriteLine(string)"/> and writes
        /// no telemetry.
        /// </summary>
        /// <param name="categoryName">
        /// Category the entries are written under, which is what a <c>logLevel</c> section in
        /// <c>host.json</c> or <c>appsettings.json</c> filters on.
        /// </param>
        /// <param name="minimumLevel">
        /// Level below which the framework drops entries before the host sees them. It defaults to
        /// <see cref="XrmLogLevel.Trace"/>, leaving the host the only one filtering.
        /// </param>
        IXrmFrameworkOptionBuilder UseHostLogging(string categoryName = "XrmFramework",
            XrmLogLevel minimumLevel = XrmLogLevel.Trace);
    }

    public class XrmFrameworkOptionBuilder : IXrmFrameworkOptionBuilder
    {
        public IServiceCollection ServiceCollection { get; }

        public XrmFrameworkOptionBuilder(IServiceCollection serviceCollection)
        {
            ServiceCollection = serviceCollection;
        }

        internal string ConnectionString { get; private set; }

        internal bool WebApiUsage { get; private set; }

        internal bool UsesHostLogging { get; private set; }

        internal string LoggerCategory { get; private set; }

        internal XrmLogLevel LoggerMinimumLevel { get; private set; }

        public IXrmFrameworkOptionBuilder UseConnectionString(string connectionString)
        {
            ConnectionString = connectionString;

            return this;
        }

        public IXrmFrameworkOptionBuilder UseHostLogging(string categoryName = "XrmFramework",
            XrmLogLevel minimumLevel = XrmLogLevel.Trace)
        {
            UsesHostLogging = true;
            LoggerCategory = categoryName;
            LoggerMinimumLevel = minimumLevel;

            return this;
        }
    }
}

#endif
