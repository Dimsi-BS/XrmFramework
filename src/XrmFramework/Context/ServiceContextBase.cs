// Copyright (c) Christophe Gondouin (CGO Conseils). All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace XrmFramework
{
    public class ServiceContextBase : IServiceContext, ILoggerAccessor
    {
        public LogServiceMethod LogServiceMethod => Logger.LogWithMethodName;

        // Services exposed only by a plugin's execution pipeline (via IServiceProvider).
        // A ServiceContextBase is built outside the pipeline (from an IOrganizationService):
        // these services are not available there.
        public IServiceEndpointNotificationService NotificationService =>
            throw new NotSupportedException(
                "NotificationService is only available within a plugin's execution pipeline, not in a ServiceContextBase.");

        public IManagedIdentityService ManagedIdentityService =>
            throw new NotSupportedException(
                "ManagedIdentityService is only available within a plugin's execution pipeline, not in a ServiceContextBase.");

        public ServiceContextBase(IOrganizationService service)
        {
            Logger = LoggerFactory.GetLogger(this, Console.WriteLine);
            AdminOrganizationService = service;
            OrganizationService = service;
            CorrelationId = Guid.NewGuid();

            var response = (WhoAmIResponse)service.Execute(new WhoAmIRequest());
            UserId = response.UserId;
            InitiatingUserId = response.UserId;
            BusinessUnitRef = new EntityReference("businessunit", response.BusinessUnitId);

            var organization = service.Retrieve("organization", response.OrganizationId, new ColumnSet("name"));
            OrganizationName = organization.GetAttributeValue<string>("name");
        }

        public ServiceContextBase(IOrganizationService service, LogMethod log) : this(service)
        {
            Logger = LoggerFactory.GetLogger(this, log);
        }

        public ServiceContextBase(IOrganizationService service, IOrganizationService adminService)
            : this(service)
        {
            AdminOrganizationService = adminService;
        }

        public ServiceContextBase(IOrganizationService service, IOrganizationService adminService, LogMethod log)
            : this(service, log)
        {
            AdminOrganizationService = adminService;
        }

        /// <summary>
        /// Builds a context whose logging also reaches <paramref name="telemetrySink"/>, the way a
        /// plugin's context reaches Application Insights. Used by <c>AddXrmFramework</c> to route
        /// the framework's logging to the host's logger.
        /// </summary>
        /// <param name="service">Service the context reads and writes Dataverse with.</param>
        /// <param name="log">Tracing channel, written to whatever the level.</param>
        /// <param name="telemetrySink">Secondary channel, carrying the levels and the scopes.</param>
        /// <param name="minimumTelemetryLevel">
        /// Level below which nothing reaches <paramref name="telemetrySink"/>. Leave it null to let
        /// <see cref="TelemetryOptionsAttribute"/> decide, pass a level when the sink filters on its
        /// own and the framework must stop filtering ahead of it.
        /// </param>
        public ServiceContextBase(IOrganizationService service, LogMethod log,
            ITelemetrySink telemetrySink, XrmLogLevel? minimumTelemetryLevel = null)
            : this(service)
        {
            Logger = LoggerFactory.GetLogger(this, log, telemetrySink, minimumTelemetryLevel);
        }

        public IOrganizationService AdminOrganizationService
        {
            get;
        }

        public Guid CorrelationId { get; }

        public IOrganizationService OrganizationService
        {
            get;
        }

        public EntityReference BusinessUnitRef
        {
            get;
            set;
        }

        public Guid UserId
        {
            get;
            set;
        }

        public Guid InitiatingUserId
        {
            get;
            set;
        }

        public string OrganizationName { get; set; }

        public ILogger Logger { get; }

        public void Log(string message, params object[] paramsObject)
        {
            Logger.Log(message, paramsObject);
        }

        public void ThrowInvalidPluginException(string messageId, params object[] args)
        {
        }


        public IOrganizationService GetOrganizationService(Guid? userId)
        {
#if CORE_PROJECT
            if (OrganizationService is

#if ON_PREMISE
                Microsoft.Xrm.Tooling.Connector.CrmServiceClient
#else
                Microsoft.PowerPlatform.Dataverse.Client.ServiceClient
#endif
                client)
            {
                var clonedClient = client.Clone();
                if (userId.HasValue)
                {
                    clonedClient.CallerId = userId.Value;
                }

                return clonedClient;
            }
#endif
            return OrganizationService;
        }
    }
}
