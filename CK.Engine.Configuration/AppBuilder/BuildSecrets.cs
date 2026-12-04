using CK.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace CK.Setup;

/// <summary>
/// The secrets that a build reads: the values of the secrets of the Compile level (a <c>[Compile]</c> property, a
/// <c>"$LOCK"</c> to Compile), burnt in the binary (see <see cref="AppContextConfiguration.ApplyLocks"/>). The development
/// build reads the "#Dev/Secrets.json" file of the solution, the build of a deployment the folder of secrets named by the
/// <see cref="DirectoryVariable"/> environment variable (a file per secret, see <see cref="ConfigurationSecret.TryReadDirectory"/>).
/// </summary>
public sealed class BuildSecrets
{
    readonly IReadOnlyDictionary<string, string>? _values;
    readonly string _source;
    readonly bool _isDevelopment;

    /// <summary>
    /// The environment variable that names the folder of secrets of the build of a deployment (the same format as the one
    /// that a host reads).
    /// </summary>
    public const string DirectoryVariable = "CK_SECRETS_DIRECTORY";

    /// <summary>
    /// Initializes a new set of secrets.
    /// </summary>
    /// <param name="values">The secrets by name, null when the build has no source of secrets.</param>
    /// <param name="source">The source (for the messages): a file, a folder, or why there is none.</param>
    /// <param name="isDevelopment">
    /// Whether this is the development build: the development default of a handle (<see cref="ConfigurationSecret.DevDefaultKey"/>)
    /// is used when the secret is missing. Never for the build of a deployment.
    /// </param>
    public BuildSecrets( IReadOnlyDictionary<string, string>? values, string source, bool isDevelopment = false )
    {
        _values = values;
        _source = source;
        _isDevelopment = isDevelopment;
    }

    /// <summary>
    /// Gets the source of the secrets (for the messages).
    /// </summary>
    public string Source => _source;

    /// <summary>
    /// Gets whether this is the development build: the development defaults of the handles are used.
    /// </summary>
    public bool IsDevelopment => _isDevelopment;

    /// <summary>
    /// Creates the secrets of the development build from the content of the "#Dev/Secrets.json" file of the solution
    /// (see <see cref="AppContextConfiguration.TryLoadDevSecrets"/>).
    /// </summary>
    /// <param name="devSecrets">The secrets of the development.</param>
    /// <returns>The secrets of the build.</returns>
    public static BuildSecrets ForDevelopment( IReadOnlyDictionary<string, string> devSecrets ) => new( devSecrets, $"\"#Dev/{ConfigurationSecret.DevFileName}\"", isDevelopment: true );

    /// <summary>
    /// Loads the secrets of a build: the "#Dev/Secrets.json" file of the solution for the development build, the folder
    /// named by <see cref="DirectoryVariable"/> for the build of a deployment (none when it is not set: a secret to burn is
    /// then an error).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="configuration">The configuration of the AppContext.</param>
    /// <param name="deployment">The deployment that the run builds, null for the development build.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable (defaults to <see cref="Environment.GetEnvironmentVariable(string)"/>).</param>
    /// <param name="secrets">The secrets on success.</param>
    /// <returns>True on success, false when the file or the folder is invalid (errors are logged).</returns>
    public static bool TryLoad( IActivityMonitor monitor,
                                AppContextConfiguration configuration,
                                CentralDeployment? deployment,
                                Func<string, string?>? getEnvironmentVariable,
                                [NotNullWhen( true )] out BuildSecrets? secrets )
    {
        secrets = null;
        if( deployment == null )
        {
            if( !configuration.TryLoadDevSecrets( monitor, out var dev ) ) return false;
            secrets = ForDevelopment( dev );
            return true;
        }
        var folder = (getEnvironmentVariable ?? Environment.GetEnvironmentVariable)( DirectoryVariable );
        if( string.IsNullOrWhiteSpace( folder ) )
        {
            secrets = new BuildSecrets( null, $"the build of the deployment '{deployment.Name}' has no folder of secrets (the {DirectoryVariable} environment variable names it)" );
            return true;
        }
        if( !ConfigurationSecret.TryReadDirectory( folder, out var values, out var error ) )
        {
            monitor.Error( $"{error} ({DirectoryVariable})" );
            return false;
        }
        secrets = new BuildSecrets( values, $"the folder of secrets '{folder}' ({DirectoryVariable})" );
        return true;
    }

    /// <summary>
    /// Resolves a secret of the Compile level: its value is burnt in the binary (a warning says so). A name with the
    /// placeholders of a fleet is an error (the build is the one of all its instances), so is a missing secret, unless the
    /// development build has the development default of the handle (it is burnt, an info says so) or the handle is
    /// optional (its path is then absent: false is returned without error).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The configuration path of the value (for the messages).</param>
    /// <param name="name">The name of the secret.</param>
    /// <param name="isOptional">Whether the handle is optional (<c>"$SECRET?"</c>).</param>
    /// <param name="devDefault">The development default of the handle (<see cref="ConfigurationSecret.DevDefaultKey"/>).</param>
    /// <param name="value">The value when it is resolved.</param>
    /// <param name="success">False when an error is logged.</param>
    /// <returns>True when the value is resolved.</returns>
    public bool TryResolve( IActivityMonitor monitor, string path, string name, bool isOptional, string? devDefault, [NotNullWhen( true )] out string? value, ref bool success )
    {
        value = null;
        if( name.Contains( '{' ) )
        {
            monitor.Error( $"\"{path}\" is a secret of the Compile level: its value is burnt in the binary, but its name '{name}' uses the placeholders of the instances of a fleet, and the build is the one of all its instances." );
            success = false;
            return false;
        }
        if( _values != null && _values.TryGetValue( name, out value ) )
        {
            monitor.Warn( $"\"{path}\" is a secret of the Compile level: the value of the secret '{name}' is burnt in the binary (whoever has the binary has the secret, changing it needs a build)." );
            return true;
        }
        if( _isDevelopment && devDefault != null )
        {
            monitor.Info( $"\"{path}\" is a secret of the Compile level: the secret '{name}' is missing from {_source}, its development default is burnt in the binary." );
            value = devDefault;
            return true;
        }
        var why = _values == null ? _source : $"the secret '{name}' is missing from {_source}";
        if( isOptional )
        {
            monitor.Info( $"\"{path}\" is an optional secret of the Compile level: {why}, it is absent." );
            return false;
        }
        monitor.Error( $"\"{path}\" is a secret of the Compile level: its value is burnt in the binary, but {why}." );
        success = false;
        return false;
    }
}
