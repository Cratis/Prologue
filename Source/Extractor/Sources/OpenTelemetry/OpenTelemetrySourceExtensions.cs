// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Cratis.Prologue.Configuration;
using Cratis.Prologue.Extractor.Capturing;

namespace Cratis.Prologue.Extractor.Sources.OpenTelemetry;

/// <summary>
/// Composes the OTLP HTTP and gRPC source.
/// </summary>
internal static class OpenTelemetrySourceExtensions
{
    /// <summary>
    /// Registers metadata capture and optional upstream forwarding for OTLP traces, metrics, and logs.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="options">The OpenTelemetry capture options.</param>
    /// <param name="captureServices">The services to attribute observations to.</param>
    public static void AddOpenTelemetrySource(this IServiceCollection services, OpenTelemetryOptions options, CaptureServices captureServices)
    {
        services.AddGrpc();
        services.AddSingleton(new SpanObservationFactory(options, captureServices));
        services.AddSingleton(new MetricObservationFactory(options, captureServices));
        services.AddSingleton(new LogObservationFactory(options, captureServices));
        services.AddSingleton<OtlpUpstreamChannel>();
        services.AddSingleton<GrpcTraceForwarder>();
        services.AddSingleton<GrpcMetricsForwarder>();
        services.AddSingleton<GrpcLogsForwarder>();
        services.AddSingleton<OtlpHttpProxy>();
        services.AddHttpClient(OtlpHttpProxy.UpstreamClientName);
    }

    /// <summary>
    /// Maps the HTTP and gRPC OTLP export endpoints for traces, metrics, and logs.
    /// </summary>
    /// <param name="app">The endpoint route builder.</param>
    public static void MapOpenTelemetrySource(this IEndpointRouteBuilder app)
    {
        app.MapGrpcService<OtlpTraceGrpcService>();
        app.MapGrpcService<OtlpMetricsGrpcService>();
        app.MapGrpcService<OtlpLogsGrpcService>();
        app.MapPost(OtlpHttpProxy.TracesPath, (HttpContext context, OtlpHttpProxy proxy) => proxy.HandleTraces(context));
        app.MapPost(OtlpHttpProxy.MetricsPath, (HttpContext context, OtlpHttpProxy proxy) => proxy.HandleMetrics(context));
        app.MapPost(OtlpHttpProxy.LogsPath, (HttpContext context, OtlpHttpProxy proxy) => proxy.HandleLogs(context));
    }
}
