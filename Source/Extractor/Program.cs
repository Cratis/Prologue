// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using Cratis.Prologue.Configuration;
using Cratis.Prologue.Extractor.Capturing;
using Cratis.Prologue.Extractor.Shadowing;
using Cratis.Prologue.Extractor.Sources.Http;
using Cratis.Prologue.Extractor.Sources.OpenTelemetry;
using Cratis.Prologue.Extractor.Sources.Postgres;
using Cratis.Prologue.Extractor.Sources.SqlServer;

#if DEBUG
if (args.FirstOrDefault() == "--specifications")
{
    return await Xunit.Runner.InProc.SystemConsole.ConsoleRunner.Run(args[1..]);
}
#endif

// Force invariant culture for the backend
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// Capture configuration comes from a dedicated cratis-prologue.json file (path overridable through the
// PROLOGUE_CONFIG environment variable) — not appsettings.json. appsettings.json only carries hosting concerns.
// The file is the baseline; the environment overrides it, which is how a container or an Aspire composition
// configures a deployed extractor.
builder.Configuration.AddPrologueConfiguration(builder.Environment.ContentRootPath, reloadOnChange: true);

builder.Services.Configure<PrologueOptions>(builder.Configuration.GetSection(PrologueOptions.SectionName));

// Capture pipeline
builder.Services.AddSingleton<IObservationChannel, ObservationChannel>();
builder.Services.AddSingleton<ICorrelator, TimeWindowCorrelator>();
builder.Services.AddHostedService<CorrelationWorker>();

// Output pipeline — captures are enqueued into a buffer and drained by a background worker so output I/O never
// blocks capture (like an async logging sink). The configured output is either the Prologue API or rolling JSON files.
var prologue = builder.Configuration.GetSection(PrologueOptions.SectionName).Get<PrologueOptions>() ?? new PrologueOptions();

// The services captured from — the default service plus any named services. Every observation is attributed to one
// of them, and observations are only ever correlated within a service.
var services = CaptureServices.From(prologue);
builder.Services.AddSingleton(services);
builder.Services.AddSingleton<CaptureBuffer>();
builder.Services.AddSingleton<ICaptureStore, BufferedCaptureStore>();
builder.Services.AddHostedService<CaptureOutputWorker>();

if (prologue.Output.Kind == OutputKind.Json)
{
    builder.Services.AddSingleton<ICaptureOutput>(serviceProvider => new JsonFileCaptureOutput(
        prologue.Output.Json,
        serviceProvider.GetRequiredService<ILogger<JsonFileCaptureOutput>>()));
}
else
{
    builder.Services.AddHttpClient<ICaptureOutput, ApiCaptureOutput>(client =>
        client.BaseAddress = new Uri(prologue.Output.Api.Endpoint.TrimEnd('/') + "/"));
}

// Shadowing — commands that match a configured rule are mirrored to the new system after the legacy system answered, and
// the two decisions are compared and reported to the Receiver as parity. Without rules nothing here is registered.
var shadowing = builder.Services.AddShadowing(prologue);

builder.Services.AddHttpCommandSource(builder.Configuration);
builder.Services.AddSqlServerSources(services);
builder.Services.AddPostgresSources(services);

if (prologue.OpenTelemetry.Enabled)
{
    builder.Services.AddOpenTelemetrySource(prologue.OpenTelemetry, services);
}

var app = builder.Build();

if (shadowing.Any)
{
    app.MapReverseProxy(pipeline =>
    {
        pipeline.UseMiddleware<ShadowMiddleware>();
        pipeline.UseSessionAffinity();
        pipeline.UseLoadBalancing();
        pipeline.UsePassiveHealthChecks();
    });
}
else
{
    app.MapReverseProxy();
}

if (prologue.OpenTelemetry.Enabled)
{
    app.MapOpenTelemetrySource();
}

await app.RunAsync();
return 0;
