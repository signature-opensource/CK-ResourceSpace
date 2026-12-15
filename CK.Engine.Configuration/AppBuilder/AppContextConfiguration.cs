using CK.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace CK.Setup;

/// <summary>
/// The configuration of an AppContext, read from the "ckonf.jsonc" of its Builder (the "{Name}.Builder" project): its App
/// ("App", by default the AppContext name with a '$' before its last segment: "$Worker", "CK.Ng.Admin.$Sample") or its Apps ("Apps", the Apps keyed by their party name:
/// "$Jobs"), and its configurable real objects (its other root keys: the external world that its Apps share). It is the future root of the
/// engine: the engine still receives an <see cref="EngineConfiguration"/>, that this projects (a BinPath per App, named
/// after its ".App" project, the root of an optional "CKSetup.xml" for the engine aspects that are not deduced yet).
/// <para>
/// The paths are taken in control, top-down: everything is relative to the "ckonf.jsonc" folder; an App "$X" is the
/// "../X.App" project (its bin folder is the one of the Builder: "bin/{Configuration}/{TargetFramework}") and the
/// "../X.Host" project ("AppProject" and "HostProject" depart from this convention: the projection of the central
/// configuration always writes them). A path that leaves the solution's folder is an error.
/// </para>
/// <para>
/// The "appsettings.json" of each host is a projection of its App: its content without its compile time keys, and
/// the values that the contributors project in the root sections of the host (<see cref="AppConfiguration.ProjectValue(string, string)"/>).
/// Its "architecture.md" describes the App from its content, with its compile time choices
/// (<see cref="AppConfiguration.AddArchitecture(string, string)"/>).
/// </para>
/// </summary>
public sealed partial class AppContextConfiguration
{
    /// <summary>
    /// The file written next to the "appsettings.json" of each host: the App described from its content, with its compile
    /// time choices (see <see cref="AppConfiguration.AddArchitecture(string, string)"/>).
    /// </summary>
    public const string ArchitectureFileName = "architecture.md";

    // The "architecture.md" of an App: the App itself (its projects, its type set, its configurable types by package),
    // then the sections of the contributors, in their order.
    string GetArchitecture( AppConfiguration a, JsonObject appNode )
    {
        var nl = Environment.NewLine;
        var b = new System.Text.StringBuilder();
        b.Append( "<!-- Generated from " ).Append( _builderFolder.LastPart ).Append( '/' ).Append( _fileName ).Append( ": do not edit. -->" ).Append( nl )
         .Append( "# The App '" ).Append( a.Name ).Append( '\'' ).Append( nl ).Append( nl )
         .Append( "Its run time configuration is `appsettings.json`; this document describes it from its content and its compile time choices." ).Append( nl ).Append( nl );
        b.Append( "## The projects" ).Append( nl ).Append( nl )
         .Append( "- The App: `" ).Append( Path.GetRelativePath( a.HostProjectPath, a.AppProjectPath ).Replace( '\\', '/' ) ).Append( '`' ).Append( nl )
         .Append( "- The Builder: `" ).Append( Path.GetRelativePath( a.HostProjectPath, _builderFolder ).Replace( '\\', '/' ) ).Append( '`' ).Append( nl ).Append( nl );
        b.Append( "## The type set" ).Append( nl ).Append( nl )
         .Append( "The types of the Model packages that the App project references (its heads and what they bring)." ).Append( nl );
        bool first = true;
        foreach( var key in new[] { "Types", "ExcludedTypes" } )
        {
            if( appNode[key] is not JsonNode n ) continue;
            if( first ) b.Append( nl );
            first = false;
            var items = n is JsonArray array ? array.Select( i => i?.ToString() ?? "" ).ToList() : [n.ToString()];
            b.Append( "- " ).Append( key ).Append( ": " )
             .Append( items.Count == 0 ? "*(none)*" : string.Join( ", ", items.Select( i => $"`{i}`" ) ) ).Append( nl );
        }
        b.Append( nl );
        if( a.ConfigurableTypes.Count > 0 )
        {
            b.Append( "## The configurable types by package" ).Append( nl ).Append( nl )
             .Append( "| Package | Configurable types |" ).Append( nl ).Append( "|---|---|" ).Append( nl );
            foreach( var g in a.ConfigurableTypes.GroupBy( t => t.Assembly.GetName().Name ).OrderBy( g => g.Key, StringComparer.Ordinal ) )
            {
                var names = g.Select( t => t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.Name ?? t.Name )
                             .Distinct( StringComparer.OrdinalIgnoreCase )
                             .Order( StringComparer.OrdinalIgnoreCase );
                b.Append( "| " ).Append( g.Key ).Append( " | " ).Append( string.Join( ", ", names ) ).Append( " |" ).Append( nl );
            }
            b.Append( nl );
        }
        foreach( var (title, markdown) in a.Architecture )
        {
            b.Append( "## " ).Append( title ).Append( nl ).Append( nl ).Append( markdown.ReplaceLineEndings( nl ).Trim( '\r', '\n' ).TrimEnd() ).Append( nl ).Append( nl );
        }
        // The root keys that nothing of the App owns: the builder trusts them (the host, or a library, reads them).
        var others = appNode.Select( kv => kv.Key )
                            .Where( k => !k.StartsWith( '$' )
                                         && !AppStructuralKeys.Contains( k )
                                         && !a.ConfigurableTypeKeys.Contains( k ) )
                            .ToList();
        if( others.Count > 0 )
        {
            b.Append( "## The other root keys" ).Append( nl ).Append( nl )
             .Append( "The App owns none of them (no configurable type, no structural key): they are the sections that its host reads." ).Append( nl ).Append( nl )
             .Append( string.Join( ", ", others.Select( k => $"`{k}`" ) ) ).Append( nl ).Append( nl );
        }
        return b.ToString().TrimEnd() + nl;
    }

    /// <summary>
    /// Writes the "architecture.md" of each host: the App described from its content, with its compile time choices
    /// (see <see cref="AppConfiguration.AddArchitecture(string, string)"/>). The App builder calls it after a successful
    /// engine run, once the sections of the engines are added (after the ones of its contributors): a failed run
    /// writes nothing (the last file stays, as the generated code). A file is written only when it changes.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <returns>True on success, false on error.</returns>
    public bool WriteArchitecture( IActivityMonitor monitor )
    {
        bool success = true;
        for( int i = 0; i < _apps.Count; ++i )
        {
            var a = _apps[i];
            success &= Write( monitor, a.HostProjectPath.AppendPart( ArchitectureFileName ), GetArchitecture( a, _appNodes[i] ) );
        }
        return success;
    }

    bool Write( IActivityMonitor monitor, NormalizedPath file, string text )
    {
        try
        {
            if( File.Exists( file ) && File.ReadAllText( file ) == text ) return true;
            File.WriteAllText( file, text );
            monitor.Info( $"'{file}' written from '{_builderFolder.AppendPart( _fileName )}'." );
            return true;
        }
        catch( Exception ex )
        {
            monitor.Error( $"While writing '{file}'.", ex );
            return false;
        }
    }

    // The compile time keys of an App (not projected).
    static readonly string[] _appKeys = ["Name", "AppProject", "HostProject", "Types", "ExcludedTypes", "CompileOption", "GenerateSourceFiles"];

    /// <summary>
    /// Gets the keys of a "CKSetup.xml" BinPath that an App doesn't accept (case insensitive): <c>"Assemblies"</c> and
    /// <c>"DiscoverAssembliesFromPath"</c>. The packages of an App are the references of its App project (its heads,
    /// with what they bring): its set is their Model assemblies, minus its <c>"ExcludedTypes"</c>, plus the single types
    /// of its <c>"Types"</c>.
    /// </summary>
    public static IReadOnlySet<string> RetiredAppKeys { get; } = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
    {
        "Assemblies", "DiscoverAssembliesFromPath"
    };

    /// <summary>
    /// Gets the structural keys of the root of an AppContext (case insensitive): its <c>"App"</c> or its <c>"Apps"</c>,
    /// and its <c>"RootPath"</c> in the central configuration of a solution. Its other root keys are the sections of its
    /// configurable real objects (see <see cref="ConfigurableRealObjectAttribute"/>).
    /// </summary>
    public static IReadOnlySet<string> StructuralKeys { get; } = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
    {
        "App", "Apps", CentralConfiguration.RootPathKey, "$schema"
    };

    /// <summary>
    /// Gets the structural keys of an App (case insensitive): its compile time keys (its name, its projects, its type set:
    /// they are never projected in the host's "appsettings.json") and the keys of a fleet (<c>"InstanceCount"</c>,
    /// <c>"Instances"</c>, <c>"MaxInstanceCount"</c>: the host reads them). The other root keys of an App are the sections
    /// of its configurable types, what its contributors handle, and the sections that its host reads.
    /// </summary>
    public static IReadOnlySet<string> AppStructuralKeys { get; } = new HashSet<string>(
        _appKeys.Concat( [ConfigurationTemplate.InstanceCountKey, ConfigurationTemplate.InstancesKey, ConfigurationTemplate.MaxInstanceCountKey] ),
        StringComparer.OrdinalIgnoreCase );

    /// <summary>
    /// Gets the root keys of the configuration of a host that the host itself reads (case insensitive): the values of
    /// its secrets (<see cref="ConfigurationSecret.SectionName"/>) and the instance of a fleet (<c>"Instance"</c>). No
    /// configurable type can be named like them.
    /// </summary>
    public static IReadOnlySet<string> HostKeys { get; } = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
    {
        ConfigurationSecret.SectionName, "Instance"
    };

    static readonly JsonSerializerOptions _writeOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    readonly NormalizedPath _builderFolder;
    // The name of the file read: "ckonf.jsonc", or "ckonf.json" (its former name).
    readonly string _fileName;
    ImmutableConfigurationSection _configuration;
    // The configuration of the engine (Configuration), as read: ApplySecretDeclarations changes its secrets.
    readonly JsonObject _engineRoot;
    readonly IReadOnlyList<JsonObject> _appNodes;
    readonly IReadOnlyList<AppConfiguration> _apps;
    // The sections of the configurable real objects: the root keys that are not structural.
    readonly JsonObject _realObjectsNode;
    readonly IReadOnlyList<ConfigurationLockEntry> _realObjectLocks;

    AppContextConfiguration( NormalizedPath builderFolder,
                             string fileName,
                             ImmutableConfigurationSection configuration,
                             JsonObject engineRoot,
                             IReadOnlyList<JsonObject> appNodes,
                             IReadOnlyList<AppConfiguration> apps,
                             JsonObject realObjectsNode,
                             IReadOnlyList<ConfigurationLockEntry> realObjectLocks )
    {
        _builderFolder = builderFolder;
        _fileName = fileName;
        _configuration = configuration;
        _engineRoot = engineRoot;
        _appNodes = appNodes;
        _apps = apps;
        _realObjectsNode = realObjectsNode;
        _realObjectLocks = realObjectLocks;
    }

    /// <summary>
    /// Gets the configuration of the AppContext: the root section (<c>"ckonf"</c>) of the "ckonf.jsonc" as the Builder read
    /// it (its <c>"$LOCK"</c> removed; the projection of the central configuration, or of a deployment's merged one, has
    /// no <c>"$PER_DEPLOYMENT"</c> marker; its secret handles as the code says them, see
    /// <see cref="ApplySecretDeclarations"/>). The engine receives it: each App finds its section in it
    /// (<see cref="FindAppSection(ImmutableConfigurationSection, string)"/>).
    /// </summary>
    public ImmutableConfigurationSection Configuration => _configuration;

    /// <summary>
    /// Gets the Apps, sorted by name.
    /// </summary>
    public IReadOnlyList<AppConfiguration> Apps => _apps;

    /// <summary>
    /// Gets the name of the engine BinPath of an App: the name of its ".App" project (its <c>"AppProject"</c>, by default
    /// <c>"../{App name without '$'}.App"</c>) without ".App".
    /// </summary>
    /// <param name="appName">The App name ("$Jobs", "Customers.$Acme").</param>
    /// <param name="appProject">The <c>"AppProject"</c> of the App, null for the convention.</param>
    /// <returns>The BinPath name.</returns>
    public static string GetBinPathName( string appName, string? appProject )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( appName );
        var project = new NormalizedPath( appProject ?? $"../{CkonfReader.BareProjectName( appName )}.App" ).LastPart;
        return project.EndsWith( ".App", StringComparison.OrdinalIgnoreCase ) ? project[..^4] : project;
    }

    /// <summary>
    /// Finds the section of the App of an engine BinPath in the configuration of an AppContext (see <see cref="Configuration"/>):
    /// <c>"App"</c> for the single App of the AppContext, otherwise the App of <c>"Apps"</c> (keyed by its name) whose BinPath has this name
    /// (see <see cref="GetBinPathName(string, string?)"/>).
    /// </summary>
    /// <param name="appContext">The configuration of the AppContext.</param>
    /// <param name="binPathName">The name of the BinPath.</param>
    /// <returns>The section of the App, null when no App has this BinPath.</returns>
    public static ImmutableConfigurationSection? FindAppSection( ImmutableConfigurationSection appContext, string binPathName )
    {
        Throw.CheckNotNullArgument( appContext );
        Throw.CheckNotNullArgument( binPathName );
        var single = appContext.TryGetSection( "App" );
        if( single != null ) return single;
        foreach( var a in appContext.TryGetSection( "Apps" )?.GetChildren() ?? [] )
        {
            if( GetBinPathName( a.Key.Trim(), a["AppProject"] ).Equals( binPathName, StringComparison.OrdinalIgnoreCase ) )
            {
                return a;
            }
        }
        return null;
    }

    /// <summary>
    /// Reads the "ckonf.jsonc" of a Builder and creates the engine configuration.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="builderFolder">The "XXX.Builder" project folder (that contains the "ckonf.jsonc").</param>
    /// <param name="msBuildOutputPath">The output path of the builder ("bin/Debug/net10.0"): the one of the ".App" projects.</param>
    /// <param name="ckSetup">The optional "CKSetup.xml" root: its aspects and its global options. It must not define BinPaths.</param>
    /// <param name="engineConfiguration">The engine configuration on success.</param>
    /// <returns>The builder configuration, or null on error (errors are logged).</returns>
    public static AppContextConfiguration? Load( IActivityMonitor monitor,
                                                 NormalizedPath builderFolder,
                                                 NormalizedPath msBuildOutputPath,
                                                 XElement? ckSetup,
                                                 out EngineConfiguration? engineConfiguration )
    {
        engineConfiguration = null;
        if( !CkonfReader.TryFind( monitor, builderFolder, out var file ) ) return null;
        if( file.IsEmptyPath )
        {
            monitor.Error( $"No '{CK.Packaging.Abstractions.CKonfFile.FileName}' in the Builder '{builderFolder}'." );
            return null;
        }
        using var _ = monitor.OpenInfo( $"Reading '{file}'." );
        if( !CkonfReader.TryRead( monitor, file, out var root, out var section ) ) return null;
        if( !FindSolutionFolder( monitor, builderFolder, out var solutionFolder ) ) return null;
        // The "$LOCK" are a build input: they are removed before anything reads the configuration.
        var locks = new List<ConfigurationLockEntry>();
        if( !ConfigurationLockEntry.Extract( monitor, root, section.Path, locks ) ) return null;
        if( locks.Count > 0 ) section = ImmutableConfigurationSection.CreateFromJson( section.Path, root.ToJsonString() );
        // The engine's view, before the Apps receive the sections of the configurable real objects.
        var engineRoot = (JsonObject)root.DeepClone();

        bool success = true;
        // The root keys that are not structural are the sections of the configurable real objects, by their name: the
        // builder checks that an App holds each of them once the type sets are known.
        var realObjectsNode = new JsonObject( new JsonNodeOptions { PropertyNameCaseInsensitive = true } );
        foreach( var (key, value) in root )
        {
            if( key.Equals( CentralConfiguration.RootPathKey, StringComparison.OrdinalIgnoreCase ) )
            {
                monitor.Error( $"Unexpected \"{key}\" in '{file}': it is a key of an AppContext in the central configuration only (the folder of its projects)." );
                success = false;
                continue;
            }
            if( StructuralKeys.Contains( key ) ) continue;
            if( value is not JsonObject && value?.GetValueKind() is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) )
            {
                monitor.Error( $"Invalid \"{key}\" in '{file}': the root of an AppContext has its App (or its Apps) and the sections of its configurable real objects (an object, or true for the defaults)." );
                success = false;
                continue;
            }
            realObjectsNode[key] = value.DeepClone();
        }
        var declaredApps = CkonfReader.ReadApps( monitor, file, CkonfReader.DefaultAppName( CkonfReader.AppContextNameOf( builderFolder ) ), root, section );
        if( declaredApps == null ) return null;
        if( ckSetup != null && ckSetup.Elements( EngineConfiguration.xBinPaths ).Elements().Any() )
        {
            monitor.Error( $"The \"CKSetup.xml\" of '{builderFolder}' defines BinPaths: with a '{file.LastPart}', the BinPaths are its \"Apps\" (the \"CKSetup.xml\" may only define the engine aspects that are not deduced yet)." );
            success = false;
        }
        if( !success ) return null;

        // The Apps, sorted by name (their order means nothing: the engine's FirstBinPath is the first name).
        var apps = new List<(string Name, string BinPathName, NormalizedPath App, NormalizedPath Host, ImmutableConfigurationSection Section, JsonObject Node)>();
        var xBinPaths = new XElement( EngineConfiguration.xBinPaths );
        foreach( var (name, a, node) in declaredApps.OrderBy( a => a.Name, StringComparer.OrdinalIgnoreCase ) )
        {
            var retired = a.GetChildren().Where( c => RetiredAppKeys.Contains( c.Key ) ).Select( c => c.Key ).ToList();
            if( retired.Count > 0 )
            {
                monitor.Error( $"The App '{name}' has {string.Join( " and ", retired.Select( k => $"\"{k}\"" ) )}: an App has no such key, its packages are the references of its App project (remove {(retired.Count == 1 ? "it" : "them")})." );
                success = false;
                continue;
            }
            var bare = CkonfReader.BareProjectName( name );
            var appProject = ResolveProject( monitor, builderFolder, solutionFolder, name, a, "AppProject", $"{bare}.App" );
            var hostProject = ResolveProject( monitor, builderFolder, solutionFolder, name, a, "HostProject", $"{bare}.Host" );
            if( appProject.IsEmptyPath || hostProject.IsEmptyPath )
            {
                success = false;
                continue;
            }
            // The BinPath is named after the ".App" project ("Auth3.Jobs"): an App's name has a '$'.
            var binPathName = GetBinPathName( name, a["AppProject"] );
            var x = CreateBinPathXml( monitor, binPathName, a, appProject.Combine( msBuildOutputPath ), hostProject );
            if( x == null )
            {
                success = false;
                continue;
            }
            xBinPaths.Add( x );
            apps.Add( (name, binPathName, appProject, hostProject, a, node) );
        }
        if( !success ) return null;

        var xRoot = ckSetup != null ? new XElement( ckSetup ) : new XElement( "Setup" );
        xRoot.Elements( EngineConfiguration.xBinPaths ).Remove();
        xRoot.Add( xBinPaths );
        try
        {
            engineConfiguration = new EngineConfiguration( xRoot );
            if( engineConfiguration.BasePath.IsEmptyPath ) engineConfiguration.BasePath = builderFolder;
        }
        catch( Exception ex )
        {
            monitor.Error( $"While creating the engine configuration from '{file}'.", ex );
            return null;
        }
        var e = engineConfiguration;
        var appConfigurations = apps.Select( a => new AppConfiguration( a.Name, a.App, a.Host, a.Section, e.FindRequiredBinPath( a.BinPathName ) ) )
                                    .ToArray();
        // The "$LOCK" of an App are its own; the ones of the configurable real objects (at the root of the AppContext, or
        // in the section of a real object) are projected with their sections in the Apps (ProjectRealObjects).
        var realObjectLocks = new List<ConfigurationLockEntry>();
        foreach( var l in locks )
        {
            var app = appConfigurations.FirstOrDefault( a => IsUnder( l.ObjectPath, a.Configuration.Path ) );
            if( app != null ) app.AddLock( l );
            else if( realObjectsNode.Any( kv => IsUnder( l.ObjectPath, $"{section.Path}:{kv.Key}" ) ) )
            {
                realObjectLocks.Add( l );
            }
            else if( l.ObjectPath.Equals( section.Path, StringComparison.OrdinalIgnoreCase )
                     && realObjectsNode.Any( kv => kv.Key.Equals( l.Pattern.Split( ':' )[0], StringComparison.OrdinalIgnoreCase ) ) )
            {
                // At the root of the AppContext, a pattern starts with the name of a configurable real object.
                realObjectLocks.Add( l );
            }
            else
            {
                monitor.Error( $"{l} is outside the Apps and the configurable real objects: a \"$LOCK\" restricts the values of an App or of a configurable real object (at the root of the AppContext, its pattern starts with the name of one)." );
                success = false;
            }
        }
        if( !success ) return null;
        return new AppContextConfiguration( builderFolder,
                                            file.LastPart,
                                            section,
                                            engineRoot,
                                            apps.Select( a => a.Node ).ToArray(),
                                            appConfigurations,
                                            realObjectsNode,
                                            realObjectLocks );

        static bool IsUnder( string path, string prefix ) => path.Equals( prefix, StringComparison.OrdinalIgnoreCase )
                                                              || path.StartsWith( prefix + ":", StringComparison.OrdinalIgnoreCase );
    }

    static bool FindSolutionFolder( IActivityMonitor monitor, NormalizedPath builderFolder, out NormalizedPath solutionFolder )
    {
        for( var f = builderFolder.RemoveLastPart(); !f.IsEmptyPath; f = f.RemoveLastPart() )
        {
            if( Directory.Exists( f ) && Directory.EnumerateFiles( f, "*.sln*" ).Any( s => s.EndsWith( ".sln", StringComparison.OrdinalIgnoreCase )
                                                                                       || s.EndsWith( ".slnx", StringComparison.OrdinalIgnoreCase ) ) )
            {
                solutionFolder = f;
                return true;
            }
        }
        monitor.Error( $"No solution file (.sln or .slnx) found above '{builderFolder}': the paths of '{builderFolder.LastPart}/{CK.Packaging.Abstractions.CKonfFile.FileName}' must stay in the solution's folder." );
        solutionFolder = default;
        return false;
    }

    static NormalizedPath ResolveProject( IActivityMonitor monitor,
                                          NormalizedPath builderFolder,
                                          NormalizedPath solutionFolder,
                                          string appName,
                                          ImmutableConfigurationSection app,
                                          string key,
                                          string conventionName )
    {
        var relative = app[key] ?? $"../{conventionName}";
        NormalizedPath full = Path.GetFullPath( Path.Combine( builderFolder, relative ) );
        if( !full.StartsWith( solutionFolder, strict: true ) )
        {
            monitor.Error( $"The path '{relative}' of \"{app.Path}:{key}\" ('{full}') leaves the solution's folder '{solutionFolder}'." );
            return default;
        }
        if( !Directory.Exists( full ) )
        {
            monitor.Error( $"The project folder '{full}' of the App '{appName}' doesn't exist{(app[key] == null ? $" (by convention: '{conventionName}'; \"{key}\" departs from it)" : "")}." );
            return default;
        }
        return full;
    }

    // The development defaults of the handles ("$DEV_DEFAULT"), wherever they are: a deployment never has them.
    internal static void RemoveDevDefaults( JsonNode? n )
    {
        if( n is JsonObject o )
        {
            foreach( var k in o.Select( kv => kv.Key ).Where( ConfigurationSecret.IsDevDefaultKey ).ToList() ) o.Remove( k );
            foreach( var (_, c) in o ) RemoveDevDefaults( c );
        }
        else if( n is JsonArray array )
        {
            foreach( var c in array ) RemoveDevDefaults( c );
        }
    }

    // The engine's BinPath: the same XML as a "CKSetup.xml" BinPath, so that the engine receives what it always received.
    static XElement? CreateBinPathXml( IActivityMonitor monitor,
                                       string name,
                                       ImmutableConfigurationSection a,
                                       NormalizedPath binFolder,
                                       NormalizedPath hostProject )
    {
        // The packages of an App are the references of its App project (its heads, with what they bring): the engine
        // discovers its folder. Its "ExcludedTypes" cut them, its "Types" add single types.
        var x = new XElement( EngineConfiguration.xBinPath,
                              new XAttribute( EngineConfiguration.xName, name ),
                              new XAttribute( EngineConfiguration.xPath, binFolder ),
                              new XAttribute( EngineConfiguration.xDiscoverAssembliesFromPath, true ),
                              new XElement( EngineConfiguration.xProjectPath, hostProject.Path ) );
        if( a["CompileOption"] is string compile ) x.Add( new XElement( EngineConfiguration.xCompileOption, compile ) );
        if( a["GenerateSourceFiles"] is string generate ) x.Add( new XElement( EngineConfiguration.xGenerateSourceFiles, generate ) );
        var excluded = ReadList( a, "ExcludedTypes" );
        if( excluded.Count > 0 ) x.Add( new XElement( EngineConfiguration.xExcludedTypes, excluded.Select( t => new XElement( EngineConfiguration.xType, t ) ) ) );
        var types = a.TryGetSection( "Types" );
        if( types != null )
        {
            var xTypes = new XElement( EngineConfiguration.xTypes );
            foreach( var t in types.GetChildren() )
            {
                // A type is its assembly qualified name. Its kind is not configured: a type of the stack declares it
                // (the attributes and interfaces of CK.Abstractions), an adapter package declares the one of an
                // external type ([assembly: AddType( typeof( X ), kind )]).
                var typeName = t.Value;
                if( string.IsNullOrWhiteSpace( typeName ) )
                {
                    monitor.Error( $"Invalid \"{t.Path}\": a type is its assembly qualified name. The kind of an external type is declared by an adapter package ([assembly: AddType( typeof( X ), kind )]), not by the configuration." );
                    return null;
                }
                // The packages of an App are the heads of its App project (its references): "Types" has single types only.
                if( !TypeNamePattern.TryGetPackageName( typeName, out var package, out var error ) )
                {
                    monitor.Error( $"Invalid \"{t.Path}\": {error}" );
                    return null;
                }
                if( package != null )
                {
                    monitor.Error( $"Invalid \"{t.Path}\": '{typeName}' is a package. The packages of an App are the references of its App project (its PackageReference '{package}'): its \"Types\" has single types only." );
                    return null;
                }
                xTypes.Add( new XElement( EngineConfiguration.xType, typeName ) );
            }
            x.Add( xTypes );
        }
        return x;
    }

    static List<string> ReadList( ImmutableConfigurationSection c, string key )
    {
        var value = c[key];
        return value != null
                ? value.Split( ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ).ToList()
                : c.TryGetSection( key )?.GetChildren()
                                         .Select( v => v.Value )
                                         .Where( v => !string.IsNullOrWhiteSpace( v ) )
                                         .Select( v => v!.Trim() )
                                         .ToList()
                  ?? [];
    }

    /// <summary>
    /// Writes the "appsettings.json" of each host: the content of its App without its compile time keys (the ones of
    /// the App, and the ones the contributors declared), the values the contributors project. A file is written only
    /// when it changes. The build of a deployment removes the development defaults of the handles
    /// (<see cref="ConfigurationSecret.DevDefaultKey"/>): a deployed host never uses them.
    /// <para>
    /// The "architecture.md" is written by <see cref="WriteArchitecture(IActivityMonitor)"/>, after the engine run.
    /// </para>
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="isDeployment">Whether this is the build of a deployment.</param>
    /// <returns>True on success, false on error.</returns>
    public bool WriteProjections( IActivityMonitor monitor, bool isDeployment = false )
    {
        bool success = true;
        for( int i = 0; i < _apps.Count; ++i )
        {
            var a = _apps[i];
            var node = (JsonObject)_appNodes[i].DeepClone();
            foreach( var k in _appKeys ) node.Remove( k );
            foreach( var path in a.CompileKeys ) Remove( node, path.Split( ':' ), a.ConfigurableTypeKeys );
            // A declaration that the removal emptied stays: it is written as true.
            foreach( var path in a.DeclarationKeys ) KeepDeclaration( node, path.Split( ':' ) );
            // The burnt values are in the generated code, not in the file.
            foreach( var path in a.BurntKeys ) Remove( node, path.Split( ':' ), a.ConfigurableTypeKeys );
            // A configurable type has no activation: an empty section (or true) says nothing, it is not written.
            foreach( var key in node.Select( kv => kv.Key ).Where( a.ConfigurableTypeKeys.Contains ).ToList() )
            {
                if( node[key] is JsonObject { Count: 0 } || node[key]?.GetValueKind() is JsonValueKind.True ) node.Remove( key );
            }
            if( !SetValues( monitor, a, node, isDeployment ) )
            {
                success = false;
                continue;
            }
            if( isDeployment ) RemoveDevDefaults( node );
            var text = $"// Generated from {_builderFolder.LastPart}/{_fileName}: do not edit.{Environment.NewLine}"
                       + node.ToJsonString( _writeOptions )
                       + Environment.NewLine;
            success &= Write( monitor, a.HostProjectPath.AppendPart( "appsettings.json" ), text );
        }
        return success;

        // A value in an array is kept: removing it would shift the indices of the next ones.
        // In the section of a configurable type, an object that the removal empties is removed with it (an item of an
        // array is kept): the section itself is removed once it is empty.
        static void Remove( JsonObject o, string[] path, IReadOnlySet<string> configurableTypeKeys )
        {
            JsonNode? n = o;
            var emptied = configurableTypeKeys.Contains( path[0] ) ? new List<(JsonObject Parent, string Key)>() : null;
            for( int i = 0; i < path.Length - 1; ++i )
            {
                var next = n switch
                {
                    JsonObject obj => obj[path[i]],
                    JsonArray a when int.TryParse( path[i], out var idx ) && idx >= 0 && idx < a.Count => a[idx],
                    _ => null
                };
                if( next == null ) return;
                if( emptied != null )
                {
                    // The root key is handled once all the removals are done.
                    if( n is not JsonObject p ) emptied.Clear();
                    else if( i > 0 ) emptied.Add( (p, path[i]) );
                }
                n = next;
            }
            if( n is not JsonObject parent || !parent.Remove( path[^1] ) || emptied == null ) return;
            for( int i = emptied.Count - 1; i >= 0 && n is JsonObject { Count: 0 }; --i )
            {
                emptied[i].Parent.Remove( emptied[i].Key );
                n = emptied[i].Parent;
            }
        }

        static void KeepDeclaration( JsonObject o, string[] path )
        {
            for( int i = 0; i < path.Length - 1; ++i )
            {
                if( o[path[i]] is not JsonObject child ) return;
                o = child;
            }
            if( o[path[^1]] is JsonObject { Count: 0 } ) o[path[^1]] = true;
        }

        // The values projected by the contributors: their root section can't be a key of the App.
        static bool SetValues( IActivityMonitor monitor, AppConfiguration a, JsonObject node, bool isDeployment )
        {
            bool success = true;
            foreach( var (path, value) in a.ProjectedValues.OrderBy( kv => kv.Key, StringComparer.OrdinalIgnoreCase ) )
            {
                // A burnt value is in the generated code, not in the file (a burnt secret: its value, not its handle nor
                // its development default). A deployment has no development default.
                if( a.BinPathConfiguration.CompiledValues.ContainsKey( path )
                    || ((ConfigurationSecret.IsHandlePath( path, out var valuePath ) || ConfigurationSecret.IsDevDefaultPath( path, out valuePath ))
                        && a.BinPathConfiguration.CompiledLocks.Contains( valuePath ))
                    || (isDeployment && ConfigurationSecret.IsDevDefaultPath( path, out _ )) )
                {
                    continue;
                }
                var parts = path.Split( ':' );
                if( a.Configuration.TryGetSection( parts[0] ) != null )
                {
                    monitor.Error( $"The key '{parts[0]}' of {a} is the root section in which '{path}' is projected: it can't be a key of the App." );
                    success = false;
                    continue;
                }
                if( a.ConfigurableTypeKeys.Contains( parts[0] ) )
                {
                    monitor.Error( $"The root section '{parts[0]}' in which '{path}' is projected for {a} is the section of a configurable type of the App: a name has one owner." );
                    success = false;
                    continue;
                }
                var o = node;
                for( int i = 0; i < parts.Length - 1; ++i )
                {
                    if( o[parts[i]] is not JsonObject child )
                    {
                        child = new JsonObject();
                        o[parts[i]] = child;
                    }
                    o = child;
                }
                o[parts[^1]] = value;
            }
            return success;
        }
    }
}
