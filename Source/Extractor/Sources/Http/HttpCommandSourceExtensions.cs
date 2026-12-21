// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Yarp.ReverseProxy.Transforms.Builder;

namespace Cratis.Prologue.Extractor.Sources.Http;

/// <summary>
/// Registers HTTP command capture on the reverse proxy.
/// </summary>
internal static class HttpCommandSourceExtensions
{
    /// <summary>
    /// Configures the reverse proxy and its command-capturing transform.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The host configuration that contains the reverse proxy section.</param>
    public static void AddHttpCommandSource(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddReverseProxy().LoadFromConfig(configuration.GetSection("ReverseProxy"));
        services.AddSingleton<ITransformProvider, CommandCaptureTransform>();
    }
}
