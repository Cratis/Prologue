// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Cratis.Prologue.Extractor.Capturing;

namespace Cratis.Prologue.Extractor.Sources.SqlServer;

/// <summary>
/// Registers the SQL Server change sources.
/// </summary>
internal static class SqlServerSourceExtensions
{
    /// <summary>
    /// Adds one hosted source per configured database, publishing observations for the service that owns it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="captureServices">The default and named services to capture from.</param>
    public static void AddSqlServerSources(this IServiceCollection services, CaptureServices captureServices)
    {
        foreach (var (service, sqlServer) in captureServices.All.SelectMany(captureService => captureService.SqlServer.Select(sqlServer => (captureService.Name, sqlServer))))
        {
            services.AddSingleton<IHostedService>(serviceProvider => new SqlServerChangeSource(
                sqlServer,
                new ServiceObservationChannel(serviceProvider.GetRequiredService<IObservationChannel>(), service),
                new SqlServerChangeCapturePreparer(
                    sqlServer,
                    serviceProvider.GetRequiredService<ILogger<SqlServerChangeCapturePreparer>>()),
                new SqlServerSchemaCapture(
                    sqlServer,
                    serviceProvider.GetRequiredService<ILogger<SqlServerSchemaCapture>>()),
                serviceProvider.GetRequiredService<ILogger<SqlServerChangeSource>>()));
        }
    }
}
