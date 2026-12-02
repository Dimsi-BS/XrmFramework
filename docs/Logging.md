# Logging and telemetry

XrmFramework writes logs to two channels at once:

| Channel | Backed by | Where it lands | Retention |
|---|---|---|---|
| Tracing | `Microsoft.Xrm.Sdk.ITracingService` | `PluginTraceLog` table (plugin trace logs) | 24 h, 10 kb per execution |
| Telemetry | `Microsoft.Xrm.Sdk.PluginTelemetry.ILogger` | the Application Insights resource configured on the environment | 90 days by default, queryable with KQL |

The tracing channel behaves exactly as before: same messages, same text, no level prefix. The
telemetry channel is additional, and writes nothing at all when the environment has no
Application Insights integration.

## Enabling Application Insights

Telemetry needs no code and no connection string in the plugin. An administrator enables it once
per environment:

> Power Platform admin center → Environments → *your environment* → Settings → Resources →
> Application Insights → Configure

Give each environment its own Application Insights resource. Until this is configured,
`ILogger` is not provided by the sandbox and the framework silently keeps tracing only.

## Writing logs from a plugin

`context.Log(...)` keeps working and now also reaches Application Insights at the `Information`
level. Level aware methods are available on plugin, Custom API, workflow and service contexts:

```csharp
public class AccountPostCreate : Plugin
{
    protected override void AddSteps()
        => AddStep(Stages.PostOperation, Messages.Create, Modes.Synchronous, AccountDefinition.EntityName, nameof(OnCreate));

    public void OnCreate(IPluginContext context, IAccountService accountService)
    {
        context.LogInformation("Account {0} created", context.PrimaryEntityId);

        using (context.BeginScope("Scoring"))
        {
            context.LogDebug("Computing score");

            try
            {
                accountService.ComputeScore(context.PrimaryEntityId);
            }
            catch (Exception e)
            {
                context.LogError(e, "Scoring failed for {0}", context.PrimaryEntityId);
                throw new InvalidPluginExecutionException(e.Message, e);
            }
        }
    }
}
```

| Method | Telemetry level | Notes |
|---|---|---|
| `Log(message, args)` | `Information` | unchanged behaviour on the tracing side |
| `Log(XrmLogLevel.X, message, args)` | explicit | |
| `LogTrace` / `LogDebug` / `LogInformation` / `LogWarning` | matching level | |
| `LogError(exception, message, args)` | `Error` | the exception is passed typed, so it shows up in the `exceptions` table |
| `LogCritical(exception, message, args)` | `Critical` | |
| `BeginScope(name)` | — | the scope shows in the `customDimensions` of every entry written inside it. No effect on the tracing channel |
| `IsTelemetryEnabled(level)` | — | guards expensive diagnostics. The tracing channel always writes, whatever it returns |

What the framework itself writes:

| Framework trace | Level |
|---|---|
| plugin entry, class name, step `Start` / `End, duration`, `Exiting` | `Information` |
| step skipped by filtering attributes, timestamps, user ids, input/shared variables dumps, workflow arguments dumps | `Debug` |
| per call traces of the generated `Logged<IService>` wrappers | `Debug` |
| exceptions caught by the plugin pipeline | `Error` |

Each step runs inside a scope named `{PluginClass}.{StepMethod}`.

## Choosing the minimum level

The default minimum level sent to Application Insights is `Information`, so the verbose dumps and
the per-service-call traces stay out of it. Change it for a whole plugin assembly with an assembly
level attribute, typically in `AssemblyInfo.cs`:

```csharp
[assembly: TelemetryOptions(XrmLogLevel.Debug)]   // send everything
[assembly: TelemetryOptions(XrmLogLevel.Warning)] // warnings and errors only
[assembly: TelemetryOptions(XrmLogLevel.None)]    // disable telemetry completely
```

Keep using the tracing channel: not every environment enables Application Insights, and plugin
trace logs remain the tool of choice while developing and debugging.

## Console applications and Azure Functions

Outside the Dataverse sandbox there is no `PluginTelemetry.ILogger`, but the host has a logger of
its own: `Microsoft.Extensions.Logging.ILogger`. `UseHostLogging` makes that logger the telemetry
channel, so everything a service writes — `context.Log(...)`, the level aware methods, and the
`Start` / `End : duration` traces the generated `Logged<IService>` wrappers emit around every
service call — reaches it with its level, its scopes and its exceptions:

```csharp
builder.Services.AddXrmFramework(opt => opt
    .UseConnectionString(builder.Configuration.GetConnectionStringOrSetting("Xrm"))
    .UseHostLogging());
```

In an Azure Function that is the host logger the Functions runtime already reports to Application
Insights, so the entries land there with the invocation they belong to, no extra wiring.

Entries are written under the `XrmFramework` category, so the level is set like any other:

```json
{
  "logging": {
    "logLevel": {
      "XrmFramework": "Debug"
    }
  }
}
```

`Debug` is the level the `Logged<IService>` wrappers trace at, so it is what shows every service
call and its duration; `Information` keeps those out while still carrying what the services log
themselves.

Two things to know:

- The host decides what is filtered, not `[assembly: TelemetryOptions]` — the framework stops
  filtering so the `logLevel` above is the only gate. Pass a level explicitly
  (`UseHostLogging(minimumLevel: XrmLogLevel.Information)`) to filter in the framework as well.
- `Console.WriteLine`, the tracing channel a context otherwise falls back on, is left unused: the
  host logger is a single destination and writing both would log every entry twice. So a message
  filtered out by the host is not printed anywhere, where it used to always reach stdout.

Without `UseHostLogging`, nothing changes: a `ServiceContextBase` keeps tracing to
`Console.WriteLine` and writes no telemetry.

The option is read by `AddXrmFramework`, in the `XrmFramework.CoreProject` package and in its on
premise counterpart alike. It falls back to the previous behaviour when the host registers no
`ILoggerFactory`, which a bare console application may well not do.

> The Application Insights logger provider of the Functions isolated worker only forwards
> `Warning` and above by default. Lower the provider's own filter if you want `Information` or
> `Debug` entries to reach the resource and not only the local `func start` console.

## Querying Application Insights

Entries written by your plugins run in the sandbox, so they carry
`cloud_RoleInstance == "SandboxRoleInstance"`:

```kusto
traces
| where cloud_RoleInstance == "SandboxRoleInstance"
| where timestamp > ago(30m)
| project timestamp, message, severityLevel, customDimensions
| order by timestamp desc
```

Entries written inside a given scope — the scope name is carried by `customDimensions`, inspect
one row to see under which key your resource stores it:

```kusto
traces
| where cloud_RoleInstance == "SandboxRoleInstance"
| where customDimensions contains "AccountPostCreate.OnCreate"
| project timestamp, message, severityLevel, customDimensions
```

Exceptions logged with `LogError` / `LogCritical`:

```kusto
exceptions
| where cloud_RoleInstance == "SandboxRoleInstance"
| project timestamp, type, outerMessage, customDimensions
```

Entries of one request are correlated by `operation_ParentId`, which matches the request id
returned in the response headers of the originating Web API call.

## Limitations

- Telemetry is unavailable in a Plugin Registration Tool profiling/debug session and in a
  XrmFramework [RemoteDebugger](RemoteDebugger.md) session: the replayed service provider does not
  offer `ILogger`. Tracing keeps working, so nothing is lost locally.
- Console applications and Azure Functions (contexts built on `ServiceContextBase`) have no
  sandbox telemetry logger. Route their logging to the host's own logger with `UseHostLogging`,
  described above; without it the level aware methods still work and fall back to the host log
  (`Console.WriteLine` by default).
- A custom logger declared with `[assembly: LoggerClass(typeof(MyLogger))]` keeps telemetry as
  long as it derives from `DefaultLogHelper`. A class implementing `ILogger` from scratch writes
  to its own channel only.
- Sampling is not implemented on the plugin side; configure it on the Application Insights
  resource if ingestion volume becomes a concern.
