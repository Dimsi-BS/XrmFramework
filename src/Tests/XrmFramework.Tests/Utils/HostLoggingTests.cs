// Copyright (c) Christophe Gondouin (CGO Conseils). All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Moq;
using NUnit.Framework;

namespace XrmFramework.Tests.Utils
{
    /// <summary>
    /// Covers the path a host outside the Dataverse sandbox takes — an Azure Function, a console
    /// application on a generic host — to route the framework's logging to its own logger: a
    /// <see cref="ITelemetrySink"/> handed to <see cref="ServiceContextBase"/>, and the minimum
    /// level that keeps the framework from filtering ahead of that host.
    /// </summary>
    [TestFixture]
    public class HostLoggingTests
    {
        private FakeTelemetrySink _sink = null!;
        private List<string> _traces = null!;

        [SetUp]
        public void InitTests()
        {
            _sink = new FakeTelemetrySink();
            _traces = new List<string>();
        }

        // ─────────────────────────────────────────────────────────────
        //  LoggerFactory — who decides the minimum telemetry level
        // ─────────────────────────────────────────────────────────────

        [Test]
        public void GetLogger_WithoutMinimumLevel_KeepsTheHistoricalInformationGate()
        {
            var logger = (DefaultLogHelper)LoggerFactory.GetLogger(BuildContext(), Trace, _sink);

            Assert.That(logger.MinimumTelemetryLevel, Is.EqualTo(XrmLogLevel.Information));
            Assert.That(logger.IsTelemetryEnabled(XrmLogLevel.Debug), Is.False);
        }

        [Test]
        public void GetLogger_WithMinimumLevel_LetsTheHostFilterInstead()
        {
            var logger = (DefaultLogHelper)LoggerFactory.GetLogger(BuildContext(), Trace, _sink, XrmLogLevel.Trace);

            Assert.That(logger.MinimumTelemetryLevel, Is.EqualTo(XrmLogLevel.Trace));
            Assert.That(logger.IsTelemetryEnabled(XrmLogLevel.Debug), Is.True);
        }

        [Test]
        public void GetLogger_WithoutSink_FallsBackToTheNullSink()
        {
            var logger = (DefaultLogHelper)LoggerFactory.GetLogger(BuildContext(), Trace, null, XrmLogLevel.Trace);

            Assert.That(logger.TelemetrySink, Is.SameAs(NullTelemetrySink.Instance));
            Assert.That(logger.IsTelemetryEnabled(XrmLogLevel.Critical), Is.False);
        }

        // ─────────────────────────────────────────────────────────────
        //  ServiceContextBase — the context AddXrmFramework builds
        // ─────────────────────────────────────────────────────────────

        [Test]
        public void ServiceContext_WithoutSink_WritesToTheTracingChannelOnly()
        {
            var context = new ServiceContextBase(BuildOrganizationService(), Trace);

            context.Log("Hello");

            Assert.That(_traces.Single(), Is.EqualTo("Hello"));
            Assert.That(_sink.Entries, Is.Empty);
        }

        [Test]
        public void ServiceContext_WithHostSink_SendsLoggedServiceTracesAtDebugLevel()
        {
            var context = BuildHostLoggingContext();

            // What a generated Logged<IService> wrapper calls on each method it wraps.
            context.LogServiceMethod("GetAccount", "Start: recordRef = {0}", "account|1");

            var entry = _sink.Entries.Single();
            Assert.That(entry.Level, Is.EqualTo(XrmLogLevel.Debug));
            Assert.That(entry.Message, Is.EqualTo("GetAccount : Start: recordRef = account|1"));
        }

        [Test]
        public void ServiceContext_WithHostSink_LeavesTheTracingChannelUnused()
        {
            var context = BuildHostLoggingContext();

            context.Log("Hello");
            context.LogServiceMethod("GetAccount", "Start");

            // The host logger is the single destination: writing both channels would duplicate
            // every entry.
            Assert.That(_traces, Is.Empty);
            Assert.That(_sink.Entries, Has.Count.EqualTo(2));
        }

        [Test]
        public void ServiceContext_WithHostSink_CarriesLevelsAndScopes()
        {
            var context = BuildHostLoggingContext();

            using (context.BeginScope("HttpHealthTest"))
            {
                context.LogWarning("Careful");
                context.LogError(new InvalidOperationException("failed"), "Oops");
            }

            Assert.That(_sink.Scopes.Single(), Is.EqualTo("HttpHealthTest"));
            Assert.That(_sink.Entries.Select(e => e.Level),
                Is.EqualTo(new[] {XrmLogLevel.Warning, XrmLogLevel.Error}));
            Assert.That(_sink.Entries.Last().Exception, Is.Not.Null);
        }

        // ─────────────────────────────────────────────────────────────
        //  Helpers
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The context <c>AddXrmFramework</c> builds for <c>UseHostLogging</c>: a no-op tracing
        /// channel, the host sink, and no framework side level gate.
        /// </summary>
        private ServiceContextBase BuildHostLoggingContext()
            => new ServiceContextBase(BuildOrganizationService(), NoOp, _sink, XrmLogLevel.Trace);

        private void Trace(string message, params object[] args) => _traces.Add(message);

        private static void NoOp(string message, params object[] args)
        {
        }

        private static IServiceContext BuildContext()
        {
            var contextMock = new Mock<IServiceContext>();
            contextMock.Setup(c => c.AdminOrganizationService).Returns((IOrganizationService)null!);

            return contextMock.Object;
        }

        /// <summary>
        /// <see cref="ServiceContextBase"/>'s constructor identifies the caller and reads the
        /// organization name before anything else.
        /// </summary>
        private static IOrganizationService BuildOrganizationService()
        {
            var serviceMock = new Mock<IOrganizationService>();

            var whoAmI = new WhoAmIResponse
            {
                Results = new ParameterCollection
                {
                    {"UserId", Guid.NewGuid()},
                    {"BusinessUnitId", Guid.NewGuid()},
                    {"OrganizationId", Guid.NewGuid()}
                }
            };

            serviceMock.Setup(s => s.Execute(It.IsAny<WhoAmIRequest>())).Returns(whoAmI);

            serviceMock
                .Setup(s => s.Retrieve("organization", It.IsAny<Guid>(), It.IsAny<ColumnSet>()))
                .Returns(new Entity("organization") {["name"] = "Contoso"});

            return serviceMock.Object;
        }

        private class SinkEntry
        {
            public SinkEntry(XrmLogLevel level, string message, Exception? exception)
            {
                Level = level;
                Message = message;
                Exception = exception;
            }

            public XrmLogLevel Level { get; }

            public string Message { get; }

            public Exception? Exception { get; }
        }

        private class FakeTelemetrySink : ITelemetrySink
        {
            public List<SinkEntry> Entries { get; } = new List<SinkEntry>();

            public List<string> Scopes { get; } = new List<string>();

            public bool IsEnabled(XrmLogLevel level) => level != XrmLogLevel.None;

            public void Write(XrmLogLevel level, string message, Exception? exception = null)
                => Entries.Add(new SinkEntry(level, message, exception));

            public IDisposable BeginScope(string name)
            {
                Scopes.Add(name);
                return NullTelemetrySink.Instance.BeginScope(name);
            }
        }
    }
}
