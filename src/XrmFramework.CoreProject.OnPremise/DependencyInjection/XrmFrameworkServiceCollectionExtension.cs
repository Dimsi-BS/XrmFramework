#if CORE_PROJECT

using BoDi;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Xrm.Sdk;
using System;
using Microsoft.Xrm.Tooling.Connector;
using XrmFramework;
using XrmFramework.DependencyInjection;

// ReSharper disable once CheckNamespace
namespace Microsoft.Extensions.DependencyInjection
{
    public static partial class XrmFrameworkServiceCollectionExtension
    {
        public static IServiceCollection AddXrmFramework(this IServiceCollection serviceCollection,
            Action<IXrmFrameworkOptionBuilder> optionsBuilderAction = null)
        {
            var optionsBuilder = new XrmFrameworkOptionBuilder(serviceCollection);
            optionsBuilderAction?.Invoke(optionsBuilder);


            serviceCollection.TryAdd(new ServiceDescriptor(typeof(CrmServiceClient), _ =>
            {
                var service = new CrmServiceClient(optionsBuilder.ConnectionString);

                return service;
            }, ServiceLifetime.Scoped));

            serviceCollection.TryAdd(new ServiceDescriptor(typeof(IOrganizationService), sp => sp.GetRequiredService<CrmServiceClient>(), ServiceLifetime.Scoped));

            serviceCollection.TryAdd(new ServiceDescriptor(typeof(IServiceContext),
                sp => CreateServiceContext(sp, optionsBuilder), ServiceLifetime.Scoped));

            serviceCollection.TryAdd(new ServiceDescriptor(typeof(IObjectContainer), sp =>
            {
                var serviceContext = sp.GetRequiredService<IServiceContext>();

                var objectContainer = new ObjectContainer();

                objectContainer.RegisterInstanceAs(serviceContext);

                InternalDependencyProvider.RegisterDefaults(objectContainer);

                return objectContainer;
            }, ServiceLifetime.Scoped));

            RegisterServices(serviceCollection);

            RegisterCustomService(serviceCollection);
            return serviceCollection;
        }

        private static IServiceContext CreateServiceContext(IServiceProvider serviceProvider, XrmFrameworkOptionBuilder optionsBuilder)
        {
            var orgService = serviceProvider.GetService<IOrganizationService>();

            if (!optionsBuilder.UsesHostLogging)
            {
                return new ServiceContextBase(orgService);
            }

            // A host without a logger is a legitimate case — a bare console application, a test
            // harness — so fall back on the default context rather than failing the resolution.
            var loggerFactory = serviceProvider.GetService<ILoggerFactory>();

            if (loggerFactory == null)
            {
                return new ServiceContextBase(orgService);
            }

            var sink = new HostLoggerTelemetrySink(loggerFactory.CreateLogger(optionsBuilder.LoggerCategory));

            // The host logger is the only destination here: writing the tracing channel to it as
            // well would log every entry twice. The sink carries the levels and the scopes.
            return new ServiceContextBase(orgService, NoOpLog, sink, optionsBuilder.LoggerMinimumLevel);
        }

        /// <summary>
        /// Tracing channel used when the host logger is the single destination.
        /// </summary>
        private static void NoOpLog(string message, object[] args)
        {
        }

        static partial void RegisterServices(IServiceCollection serviceCollection);
        static partial void RegisterCustomService(IServiceCollection serviceCollection);
        
        private static void RegisterService<TIService>(IServiceCollection serviceCollection)
            where TIService : IService
        {
            var serviceDescriptor = new ServiceDescriptor(typeof(TIService), sp =>
            {
                var objectContainer = sp.GetRequiredService<IObjectContainer>();

                return objectContainer.Resolve(typeof(TIService));
            }, ServiceLifetime.Scoped);

            serviceCollection.Add(serviceDescriptor);
        }
    }
}

#endif
