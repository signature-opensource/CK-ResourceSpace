using CK.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json.Nodes;

namespace CK.Setup;

public sealed partial class AppContextConfiguration
{
    /// <summary>
    /// Checks the secrets (see <see cref="ConfigurationSecret"/>) of the Apps (the projected configurable real objects
    /// included): a handle
    /// (<c>{ "$SECRET": "&lt;Name&gt;" }</c>) must be alone in its object and have a valid name (the automatic one is
    /// resolved from the central configuration of a solution); a plain value where a secret is declared
    /// (<see cref="AppConfiguration.AddSecretKey(string, bool, string?)"/>, a <see cref="ConfigurationSecretValue"/> of a
    /// model) is an error: a handle keeps it out of the files (a known, risk-free value is its development default). The
    /// development default of a handle has a placeholder of an instance only in a fleet App. The name of a handle of
    /// a fleet App (a template: "InstanceCount", "Instances" or "MaxInstanceCount") may use its placeholders
    /// (<c>"Worker:{Name}:Key"</c>: a secret per instance): the name of each instance is checked (the configured ones and
    /// the first dynamic one of an Opened fleet).
    /// Called once the contributors have contributed (they declared the anchors and the secret keys).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="packageSecrets">The secrets declared by the configurable types of each App (its type set).</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public bool CheckSecrets( IActivityMonitor monitor, Func<AppConfiguration, IEnumerable<PackageConfigurationSecret>>? packageSecrets = null )
    {
        bool success = true;
        foreach( var a in _apps )
        {
            success &= CheckSecrets( monitor, a, packageSecrets?.Invoke( a ) ?? [] );
        }
        return success;
    }

    /// <summary>
    /// Checks the secrets of one App: see <see cref="CheckSecrets(IActivityMonitor, Func{AppConfiguration, IEnumerable{PackageConfigurationSecret}}?)"/>.
    /// This is public for the tests of the contributors.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="packageSecrets">The secrets declared by the configurable types of the App.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool CheckSecrets( IActivityMonitor monitor, AppConfiguration app, IEnumerable<PackageConfigurationSecret> packageSecrets )
    {
        // A fleet: the names of its handles may use its placeholders, they are checked for each instance.
        if( !ConfigurationTemplate.TryReadInstances( monitor, app.Configuration, app.Name, out var instances ) ) return false;
        List<ImmutableConfigurationSection>? resolved = null;
        if( instances != null )
        {
            resolved = new List<ImmutableConfigurationSection>();
            var checkedInstances = instances.IsOpened && instances.MaxInstanceCount > instances.Count
                                    ? instances.Append( instances.CreateDynamic( instances.Count + 1 ) )
                                    : instances;
            foreach( var i in checkedInstances )
            {
                var r = ConfigurationTemplate.Instantiate( monitor, app.Configuration, i );
                if( r == null ) return false;
                resolved.Add( r );
            }
        }
        if( !CheckHandles( monitor, app.Configuration, app.Configuration, resolved ) ) return false;
        bool success = true;
        var root = app.Configuration;
        var reported = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        foreach( var key in app.SecretKeys )
        {
            if( !ConfigurationPathPattern.TryParse( key, out var pattern, out var error ) )
            {
                monitor.Error( $"Invalid secret key '{key}' of {app}: {error}." );
                success = false;
                continue;
            }
            success &= ReportPlainValues( monitor, root, "", pattern, $"the secret key '{key}'", reported );
        }
        foreach( var p in packageSecrets )
        {
            var source = $"the secret '{p.Path}' of '{p.TypeName}'";
            var parts = p.Path?.Split( ':', 2 );
            if( parts == null || parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0 )
            {
                monitor.Error( $"Invalid {source}: its path is the section kind, then the path in the section of the type (\"Party:Schemes:*:ClientSecret\")." );
                success = false;
                continue;
            }
            if( !app.CheckSectionKind( monitor, parts[0], source ) )
            {
                success = false;
                continue;
            }
            foreach( var section in p.Sections )
            {
                if( !ConfigurationPathPattern.TryParse( $"{section}:{parts[1]}", out var pattern, out var error ) )
                {
                    monitor.Error( $"Invalid {source}: {error}." );
                    success = false;
                    break;
                }
                // The values of the parties of this kind: their own ones and the ones of their "Defaults".
                foreach( var a in app.Anchors.Where( a => a.Kinds.Contains( parts[0] ) ) )
                {
                    foreach( var objectPath in a.Fallbacks.Prepend( a.Path ) )
                    {
                        success &= ReportPlainValues( monitor, root, objectPath, pattern, source, reported );
                    }
                }
            }
        }
        return success;
    }

    static bool ReportPlainValues( IActivityMonitor monitor,
                                   ImmutableConfigurationSection root,
                                   string objectPath,
                                   ConfigurationPathPattern pattern,
                                   string source,
                                   HashSet<string> reported )
    {
        var s = objectPath.Length == 0 ? root : root.TryGetSection( objectPath );
        if( s == null ) return true;
        bool success = true;
        foreach( var (path, value) in PlainLeaves( s, "" ) )
        {
            if( !pattern.Covers( path ) ) continue;
            var full = objectPath.Length == 0 ? $"{root.Path}:{path}" : $"{root.Path}:{objectPath}:{path}";
            if( reported.Add( full ) )
            {
                // No fallback: a known, risk-free value (a public test secret, an Integrated Security connection string)
                // is the development default of a handle.
                monitor.Error( $"\"{full}\" is a secret ({source}): write a handle, {{ \"{ConfigurationSecret.HandleKey}\": \"{ConfigurationSecret.AutoName}\" }}, not its value (a known, risk-free value is its \"{ConfigurationSecret.DevDefaultKey}\")." );
                success = false;
            }
        }
        return success;

        static IEnumerable<(string Path, string Value)> PlainLeaves( ImmutableConfigurationSection s, string prefix )
        {
            foreach( var c in s.GetChildren() )
            {
                var path = prefix.Length == 0 ? c.Key : $"{prefix}:{c.Key}";
                if( c.Value != null && !ConfigurationSecret.IsHandleKey( c.Key, out _ ) && !ConfigurationSecret.IsDevDefaultKey( c.Key ) )
                {
                    yield return (path, c.Value);
                }
                foreach( var l in PlainLeaves( c, path ) ) yield return l;
            }
        }
    }

    // The handles of a section. The resolved sections are the ones of the instances of a fleet App (null otherwise): a name
    // with placeholders must be valid once resolved for each of them.
    static bool CheckHandles( IActivityMonitor monitor,
                              ImmutableConfigurationSection section,
                              ImmutableConfigurationSection root,
                              IReadOnlyList<ImmutableConfigurationSection>? resolved )
    {
        bool success = true;
        foreach( var c in section.GetChildren() )
        {
            if( ConfigurationSecret.IsHandleKey( c.Key, out _ ) )
            {
                if( c.Value != null && c.Value.Contains( '{' ) )
                {
                    if( resolved == null )
                    {
                        monitor.Error( $"The secret name '{c.Value}' at \"{c.Path}\" has a placeholder: only the handles of a fleet App (\"InstanceCount\", \"Instances\" or \"MaxInstanceCount\") use the placeholders of its instances." );
                        success = false;
                    }
                    else
                    {
                        var relative = c.Path.Substring( root.Path.Length + 1 );
                        foreach( var r in resolved )
                        {
                            var name = r[relative];
                            if( !ConfigurationSecret.IsValidName( name ) )
                            {
                                monitor.Error( $"Invalid secret name '{name}' at \"{c.Path}\" ('{c.Value}' resolved for an instance): a name is made of segments separated by ':' made of letters, digits, '_' and '-' (\"Worker:{{Name}}:Key\")." );
                                success = false;
                                break;
                            }
                        }
                    }
                }
                else if( ConfigurationSecret.IsAutoName( c.Value ) )
                {
                    monitor.Error( $"The secret name '{c.Value}' at \"{c.Path}\" is the automatic name: only the central configuration of a solution resolves it (the projection of the Builder's \"ckonf.jsonc\"), choose a name here." );
                    success = false;
                }
                else if( !ConfigurationSecret.IsValidName( c.Value ) )
                {
                    monitor.Error( $"Invalid secret name at \"{c.Path}\": a name is made of segments separated by ':' made of letters, digits, '_' and '-' (\"Duende:ClientSecret\")." );
                    success = false;
                }
                if( section.GetChildren().Count( s => !ConfigurationSecret.IsDevDefaultKey( s.Key ) ) > 1 )
                {
                    monitor.Error( $"\"{section.Path}\" is a secret handle: \"{c.Key}\" must be its only key (with its optional \"{ConfigurationSecret.DevDefaultKey}\")." );
                    success = false;
                }
            }
            else if( ConfigurationSecret.IsDevDefaultKey( c.Key ) )
            {
                // The development default of a handle: a value, beside the handle.
                if( !section.GetChildren().Any( s => ConfigurationSecret.IsHandleKey( s.Key, out _ ) ) )
                {
                    monitor.Error( $"\"{c.Path}\" is the development default of a secret handle: \"{section.Path}\" must be a handle ({{ \"{ConfigurationSecret.HandleKey}\": \"<Name>\", \"{ConfigurationSecret.DevDefaultKey}\": \"<value>\" }})." );
                    success = false;
                }
                else if( c.Value == null )
                {
                    monitor.Error( $"\"{c.Path}\" is the development default of a secret handle: it is a value, not a section." );
                    success = false;
                }
                else if( resolved == null && ConfigurationTemplate.HasPlaceholder( c.Value ) )
                {
                    // A remote party or a tenant template is instantiated after the secrets are resolved.
                    monitor.Error( $"The development default at \"{c.Path}\" has a placeholder: only the handles of a fleet App (\"InstanceCount\", \"Instances\" or \"MaxInstanceCount\") use the placeholders of its instances." );
                    success = false;
                }
            }
            else
            {
                success &= CheckHandles( monitor, c, root, resolved );
            }
        }
        return success;
    }

    /// <summary>
    /// Applies what the code says of the secrets of the Apps (once <see cref="CheckSecrets"/> succeeded): a handle of a
    /// secret that may be missing (a nullable property) is written as an optional one
    /// (<see cref="ConfigurationSecret.OptionalHandleKey"/>), the required one otherwise; in the development, a handle that
    /// has no development default receives the template of its property (<see cref="ConfigurationDevDefaultAttribute"/>,
    /// expanded by <see cref="ConfigurationSecret.ExpandDevDefault"/>). The secrets of the configurable real objects are
    /// changed at the root of the AppContext too: the engine reads them there.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="packageSecrets">The secrets declared by the configurable types of each App (its type set).</param>
    /// <param name="isDeployment">Whether this is the build of a deployment: no development default.</param>
    /// <param name="domain">The domain of the solution ({Domain}), if any.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public bool ApplySecretDeclarations( IActivityMonitor monitor,
                                         Func<AppConfiguration, IEnumerable<PackageConfigurationSecret>>? packageSecrets,
                                         bool isDeployment,
                                         string? domain )
    {
        bool success = true;
        bool engineChanged = false;
        var appContextName = CkonfReader.AppContextNameOf( _builderFolder );
        for( int i = 0; i < _apps.Count; ++i )
        {
            var app = _apps[i];
            if( !ConfigurationTemplate.TryReadInstances( monitor, app.Configuration, app.Name, out var instances ) ) return false;
            var declarations = new List<(string ObjectPath, string Pattern, bool IsOptional, string? DevDefault)>();
            foreach( var key in app.SecretKeys )
            {
                var (isOptional, devDefault) = app.GetSecretDeclaration( key );
                declarations.Add( ("", key, isOptional, devDefault) );
            }
            foreach( var p in packageSecrets?.Invoke( app ) ?? [] )
            {
                var parts = p.Path.Split( ':', 2 );
                foreach( var section in p.Sections )
                {
                    foreach( var a in app.Anchors.Where( a => a.Kinds.Contains( parts[0] ) ) )
                    {
                        foreach( var objectPath in a.Fallbacks.Prepend( a.Path ) )
                        {
                            declarations.Add( (objectPath, $"{section}:{parts[1]}", p.IsOptional, p.DevDefault) );
                        }
                    }
                }
            }
            if( declarations.Count == 0 ) continue;
            var node = (JsonObject)_appNodes[i];
            var engineApp = FindEngineAppNode( app.Name );
            bool changed = false;
            foreach( var d in declarations )
            {
                // A secret of a configurable real object: its section is at the root of the AppContext for the engine.
                var first = d.Pattern.Split( ':' )[0];
                bool isRealObject = d.ObjectPath.Length == 0 && _realObjectsNode.Any( kv => kv.Key.Equals( first, StringComparison.OrdinalIgnoreCase ) );
                var context = new SecretContext( monitor, d.Pattern, d.IsOptional, isDeployment ? null : d.DevDefault, domain, appContextName,
                                                 isRealObject ? null : app.Name, instances != null );
                changed |= context.Apply( Navigate( node, d.ObjectPath ), "" );
                if( isRealObject ) engineChanged |= context.Apply( _engineRoot, "" );
                else if( engineApp != null ) engineChanged |= context.Apply( Navigate( engineApp, d.ObjectPath ), "" );
                success &= context.Success;
            }
            if( changed ) app.Configuration = ImmutableConfigurationSection.CreateFromJson( app.Configuration.Path, node.ToJsonString() );
        }
        if( engineChanged ) _configuration = ImmutableConfigurationSection.CreateFromJson( _configuration.Path, _engineRoot.ToJsonString() );
        return success;

        JsonObject? FindEngineAppNode( string appName )
        {
            if( _engineRoot["App"] is JsonObject single && !_engineRoot.ContainsKey( "Apps" ) ) return single;
            return (_engineRoot["Apps"] as JsonObject)?.FirstOrDefault( kv => kv.Key.Equals( appName, StringComparison.OrdinalIgnoreCase ) ).Value as JsonObject;
        }

        static JsonObject? Navigate( JsonObject? o, string path )
        {
            if( o == null || path.Length == 0 ) return o;
            foreach( var s in path.Split( ':' ) )
            {
                o = o.FirstOrDefault( kv => kv.Key.Equals( s, StringComparison.OrdinalIgnoreCase ) ).Value as JsonObject;
                if( o == null ) return null;
            }
            return o;
        }
    }

    // The application of a secret declaration to the handles that its pattern names exactly (below an object).
    sealed class SecretContext
    {
        readonly IActivityMonitor _monitor;
        readonly string[] _pattern;
        readonly ConfigurationPathPattern? _parsed;
        readonly bool _isOptional;
        readonly string? _devDefault;
        readonly string? _domain;
        readonly string _appContext;
        readonly string? _app;
        readonly bool _isFleet;
        readonly int _entryIndex;

        public SecretContext( IActivityMonitor monitor, string pattern, bool isOptional, string? devDefault, string? domain, string appContext, string? app, bool isFleet )
        {
            _monitor = monitor;
            _pattern = pattern.Split( ':' );
            ConfigurationPathPattern.TryParse( pattern, out _parsed, out _ );
            _isOptional = isOptional;
            _devDefault = devDefault;
            _domain = domain;
            _appContext = appContext;
            _app = app;
            _isFleet = isFleet;
            _entryIndex = Array.FindLastIndex( _pattern, s => s == "*" );
            Success = true;
        }

        public bool Success { get; private set; }

        public bool Apply( JsonObject? o, string path )
        {
            if( o == null || _parsed == null ) return false;
            bool changed = false;
            var segments = path.Length == 0 ? 0 : path.Split( ':' ).Length;
            if( segments == _pattern.Length )
            {
                if( _parsed.Covers( path ) ) changed |= ApplyHandle( o, path );
                return changed;
            }
            foreach( var (key, value) in o.ToList() )
            {
                var childPath = path.Length == 0 ? key : $"{path}:{key}";
                if( value is JsonObject child ) changed |= Apply( child, childPath );
                else if( value is JsonArray array )
                {
                    for( int i = 0; i < array.Count; ++i )
                    {
                        if( array[i] is JsonObject item ) changed |= Apply( item, $"{childPath}:{i}" );
                    }
                }
            }
            return changed;
        }

        bool ApplyHandle( JsonObject o, string path )
        {
            var handle = o.FirstOrDefault( kv => ConfigurationSecret.IsHandleKey( kv.Key, out _ ) );
            if( handle.Key == null ) return false;
            bool changed = false;
            ConfigurationSecret.IsHandleKey( handle.Key, out var isOptional );
            if( isOptional != _isOptional )
            {
                o.Remove( handle.Key );
                o[_isOptional ? ConfigurationSecret.OptionalHandleKey : ConfigurationSecret.HandleKey] = handle.Value?.DeepClone();
                changed = true;
            }
            if( _devDefault != null && !o.Any( kv => ConfigurationSecret.IsDevDefaultKey( kv.Key ) ) )
            {
                var entry = _entryIndex >= 0 ? path.Split( ':' )[_entryIndex] : null;
                var value = ConfigurationSecret.ExpandDevDefault( _devDefault, _domain, _appContext, _app, entry );
                if( !_isFleet && ConfigurationTemplate.HasPlaceholder( value ) )
                {
                    _monitor.Error( $"The development default '{_devDefault}' of the secret '{path}' has a placeholder of an instance: only a fleet App uses them." );
                    Success = false;
                }
                else
                {
                    o[ConfigurationSecret.DevDefaultKey] = value;
                    changed = true;
                }
            }
            return changed;
        }
    }

    /// <summary>
    /// Reads the secrets of the development (the <see cref="ConfigurationSecret.DevFileName"/> file of the "#Dev" folder of
    /// the solution: the git working folder of the builder) for the engines that need a value at build time (the setup
    /// of a development database) and for the secrets of the Compile level, burnt in the binary (see
    /// <see cref="BuildSecrets"/>). They are never projected. A missing file is an empty set.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="secrets">The secrets by name.</param>
    /// <returns>True on success, false when the file is invalid (errors are logged).</returns>
    public bool TryLoadDevSecrets( IActivityMonitor monitor, [NotNullWhen( true )] out IReadOnlyDictionary<string, string>? secrets )
    {
        secrets = null;
        if( !LocalDevSolution.TryFindSolutionFolder( _builderFolder, out var solutionFolder, out _, out _ ) )
        {
            secrets = new Dictionary<string, string>();
            return true;
        }
        var file = solutionFolder.AppendPart( "#Dev" ).AppendPart( ConfigurationSecret.DevFileName );
        if( !ConfigurationSecret.TryReadFile( file, out var s, out var error ) )
        {
            monitor.Error( error );
            return false;
        }
        secrets = s;
        return true;
    }
}

/// <summary>
/// A secret of the configuration model of a configurable type of an App, whose sections are in the anchors of a kind
/// (a <see cref="ConfigurationSecretValue"/> property, see <see cref="IAppBuilderContributor.ResolveModel"/>): the builder
/// gives them to <see cref="AppContextConfiguration.CheckSecrets"/>.
/// </summary>
/// <param name="TypeName">The name of the type that declares it (for the messages).</param>
/// <param name="Sections">
/// The paths of the sections of the type relative to an anchor: its configurable name for a feature, the section in
/// each of its owners for an option (see <see cref="IAppBuilderContributor.ResolveSections"/>).
/// </param>
/// <param name="Path">The section kind, then the path of the secret in the section of the type (patterns allowed).</param>
/// <param name="IsOptional">Whether the secret may be missing (a nullable property): the builder writes an optional handle.</param>
/// <param name="DevDefault">The template of its development default (<see cref="ConfigurationDevDefaultAttribute"/>), if any.</param>
public sealed record PackageConfigurationSecret( string TypeName, IReadOnlyList<string> Sections, string Path, bool IsOptional = false, string? DevDefault = null );
