using CK.Core;
using System.Collections.Generic;

namespace CK.Setup;

/// <summary>
/// What the <see cref="IAppBuilderContributor"/> receive: the Apps of the AppContext that the Builder builds and the engine
/// configuration they complete.
/// </summary>
public sealed class AppBuilderContext
{
    /// <summary>
    /// Initializes a new context. The builder creates it; this is public for the tests of the contributors.
    /// </summary>
    /// <param name="engineConfiguration">The engine configuration.</param>
    /// <param name="apps">The Apps of the AppContext, sorted by name.</param>
    /// <param name="deployment">
    /// The deployment that this run builds (see <see cref="CentralDeployment"/>), null for the development build.
    /// </param>
    public AppBuilderContext( EngineConfiguration engineConfiguration,
                              IReadOnlyList<AppConfiguration> apps,
                              CentralDeployment? deployment = null )
    {
        Throw.CheckNotNullArgument( engineConfiguration );
        Throw.CheckNotNullArgument( apps );
        Deployment = deployment;
        EngineConfiguration = engineConfiguration;
        Apps = apps;
    }

    /// <summary>
    /// Gets the deployment that this run builds (a builder generated for it: see <see cref="CentralDeployment"/>), or
    /// null for the development build. The build of a deployment never touches a database and reads only the secrets of
    /// the Compile level (burnt, see <see cref="BuildSecrets"/>).
    /// </summary>
    public CentralDeployment? Deployment { get; }

    /// <summary>
    /// Gets the engine configuration: its BinPaths are the <see cref="Apps"/> (and the root of an optional "CKSetup.xml").
    /// </summary>
    public EngineConfiguration EngineConfiguration { get; }

    /// <summary>
    /// Gets the Apps of the AppContext, sorted by name.
    /// </summary>
    public IReadOnlyList<AppConfiguration> Apps { get; }
}
