// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Cratis.Prologue.Extractor.Capturing;

namespace Cratis.Prologue.Extractor.Sources.Postgres;

/// <summary>
/// Registers the PostgreSQL change sources.
/// </summary>
internal static class PostgresSourceExtensions
{
    /// <summary>
    /// Adds one hosted source per configured database, publishing observations for the service that owns it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="captureServices">The default and named services to capture from.</param>
    public static void AddPostgresSources(this IServiceCollection services, CaptureServices captureServices)
    {
        foreach (var (service, postgres) in captureServices.All.SelectMany(captureService => captureService.Postgres.Select(postgres => (captureService.Name, postgres))))
        {
            services.AddSingleton<IHostedService>(serviceProvider => new PostgresChangeSource(
                postgres,
                new ServiceObservationChannel(serviceProvider.GetRequiredService<IObservationChannel>(), service),
                new PostgresReplicationPreparer(
                    postgres,
                    serviceProvider.GetRequiredService<ILogger<PostgresReplicationPreparer>>()),
                new PostgresSchemaCapture(
                    postgres,
                    serviceProvider.GetRequiredService<ILogger<PostgresSchemaCapture>>()),
                serviceProvider.GetRequiredService<ILogger<PostgresChangeSource>>()));
        }
    }
}
