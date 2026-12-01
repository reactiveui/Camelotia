// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Microsoft.Extensions.Configuration;

namespace Camelotia.Presentation.Infrastructure;

/// <summary>Builds the configuration that both desktop apps read their provider settings from.</summary>
public static class CamelotiaConfiguration
{
    /// <summary>The configuration section bound to <see cref="Services.Configuration.CloudConfiguration"/>.</summary>
    internal const string CloudSectionName = "Cloud";

    /// <summary>The prefix of the environment variables the configuration reads.</summary>
    private const string EnvironmentVariablePrefix = "CAMELOTIA_";

    /// <summary>
    /// Builds the configuration from <c>appsettings.json</c> beside the app, user secrets,
    /// <c>CAMELOTIA_</c> environment variables and the command line. Later sources override earlier ones.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The configuration.</returns>
    public static IConfiguration Create(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddUserSecrets(typeof(CamelotiaConfiguration).Assembly, optional: true, reloadOnChange: false)
            .AddEnvironmentVariables(EnvironmentVariablePrefix)
            .AddCommandLine(args)
            .Build();
    }
}
