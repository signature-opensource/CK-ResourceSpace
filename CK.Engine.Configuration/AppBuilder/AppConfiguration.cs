using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// An App of the builder: declared in "ckonf.json" by its name ("Apps:{Name}"), it is its ".App" project (its code: the
/// <see cref="BinPathConfiguration.Path"/> of its engine BinPath) and its ".Host" project (its process: the
/// <see cref="BinPathConfiguration.ProjectPath"/>), that receives the projection of its <see cref="Configuration"/> (its
/// "appsettings.json", its run time keys only) and its "architecture.md" (the App described from its content, with its
/// compile time choices: see <see cref="AddArchitecture(string, string)"/>). An App hosts its root party and its tenants.
/// </summary>
public sealed class AppConfiguration
{
    readonly HashSet<string> _compileKeys;
    readonly HashSet<string> _compileValues;
    readonly HashSet<string> _declarationKeys;
    readonly Dictionary<string, string> _projectedSections;
    readonly Dictionary<string, string> _projectedValues;
    readonly List<ConfigurationLockEntry> _locks;
    readonly Dictionary<string, ConfigurationAnchor> _anchors;
    readonly HashSet<string> _anchorKinds = new( StringComparer.OrdinalIgnoreCase );
    readonly HashSet<string> _initSections;
    readonly HashSet<string> _burntKeys;
    readonly HashSet<string> _burntHandles = new( StringComparer.OrdinalIgnoreCase );
    readonly HashSet<string> _runValues;
    readonly HashSet<string> _secretKeys;
    readonly HashSet<string> _perDeploymentKeys;
    readonly HashSet<(string Kind, string Path)> _perDeploymentPartyKeys;
    readonly List<(string Title, string Markdown)> _architecture;
    readonly HashSet<string> _configurableTypeKeys = new( StringComparer.OrdinalIgnoreCase );

    /// <summary>
    /// Initializes a new App. The builder creates them from "ckonf.json"; this is public for the tests of the contributors.
    /// </summary>
    /// <param name="name">The App name.</param>
    /// <param name="appProjectPath">The ".App" project folder.</param>
    /// <param name="hostProjectPath">The ".Host" project folder.</param>
    /// <param name="configuration">The configuration of this App.</param>
    /// <param name="binPathConfiguration">The engine configuration of this App.</param>
    public AppConfiguration( string name,
                             NormalizedPath appProjectPath,
                             NormalizedPath hostProjectPath,
                             ImmutableConfigurationSection configuration,
                             BinPathConfiguration binPathConfiguration )
    {
        Name = name;
        AppProjectPath = appProjectPath;
        HostProjectPath = hostProjectPath;
        Configuration = configuration;
        BinPathConfiguration = binPathConfiguration;
        _compileKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _compileValues = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _secretKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _perDeploymentKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _perDeploymentPartyKeys = new HashSet<(string, string)>( KindPathComparer.Instance );
        _declarationKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _projectedSections = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
        _projectedValues = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
        _locks = new List<ConfigurationLockEntry>();
        _anchors = new Dictionary<string, ConfigurationAnchor>( StringComparer.OrdinalIgnoreCase );
        _initSections = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _burntKeys = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _runValues = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _architecture = new List<(string, string)>();
    }

    /// <summary>
    /// Gets the name of this App (its key in "Apps").
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the ".App" project folder.
    /// </summary>
    public NormalizedPath AppProjectPath { get; }

    /// <summary>
    /// Gets the ".Host" project folder.
    /// </summary>
    public NormalizedPath HostProjectPath { get; }

    /// <summary>
    /// Gets the configuration of this App ("Apps:{Name}"): the configuration of its host, and its compile time
    /// information.
    /// <para>
    /// The sections of the configurable real objects of its type set are projected in it by the builder, from the
    /// root of the AppContext (see <see cref="AppContextConfiguration.ProjectRealObjects"/>).
    /// </para>
    /// </summary>
    public ImmutableConfigurationSection Configuration { get; internal set; }

    /// <summary>
    /// Gets the engine configuration of this App (the engine's BinPath).
    /// </summary>
    public BinPathConfiguration BinPathConfiguration { get; }

    /// <summary>
    /// Gets or sets the configurable types of this App (the types of its packages that have a configurable name:
    /// party features, client features, options...). The builder sets them from the type group of the App before the
    /// contributors run: a contributor finds the type of a section by its name, and its model (designated by its
    /// constructor: <c>ConfigurationOwner</c> of CK.ConfigurationModel). Empty by default (the tests of the contributors
    /// set what they need).
    /// </summary>
    public IReadOnlyCollection<Type> ConfigurableTypes { get; set; } = [];

    /// <summary>
    /// Declares a root key of the <see cref="Configuration"/> that is the section of a configurable type of this App (a
    /// configurable singleton, or a configurable real object projected from the AppContext). The builder declares them;
    /// this is public for the tests. The root keys that nothing owns are the host's: the builder trusts them.
    /// </summary>
    /// <param name="key">The root key: the name of the configurable type.</param>
    public void DeclareConfigurableTypeKey( string key )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( key );
        _configurableTypeKeys.Add( key );
    }

    /// <summary>
    /// Gets the root keys declared by <see cref="DeclareConfigurableTypeKey(string)"/> (case insensitive).
    /// </summary>
    public IReadOnlySet<string> ConfigurableTypeKeys => _configurableTypeKeys;

    /// <summary>
    /// Declares a compile time key: it is never written in the projection of the <see cref="Configuration"/> (the host's
    /// "appsettings.json" has the run time keys only); the compile time choices are described in the host's
    /// "architecture.md" (see <see cref="AddArchitecture(string, string)"/>).
    /// </summary>
    /// <param name="path">The path of the key, relative to <see cref="Configuration"/> (with ':' separators).</param>
    public void AddCompileKey( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _compileKeys.Add( path );
    }

    /// <summary>
    /// Declares a <see cref="ConfigurationLevel.Compile"/> value of a model (a <see cref="CompileAttribute"/> property):
    /// a compile time key (see <see cref="AddCompileKey(string)"/>) that is also burnt: its values are written in the
    /// <see cref="BinPathConfiguration.CompiledValues"/>, the run time reads them from the generated code (where it reads
    /// the rest of its model, the host's configuration).
    /// </summary>
    /// <param name="path">The path of the value, relative to <see cref="Configuration"/> (with ':' separators).</param>
    public void AddCompileValue( string path )
    {
        AddCompileKey( path );
        _compileValues.Add( path );
    }

    /// <summary>
    /// Gets the compile time values declared by <see cref="AddCompileValue(string)"/> (they are also <see cref="CompileKeys"/>).
    /// </summary>
    public IReadOnlyCollection<string> CompileValues => _compileValues;

    /// <summary>
    /// Declares a declaration key: a section whose presence declares something (a feature of a client for instance). When
    /// the projection empties it (all its keys are compile time keys), it is written as <c>true</c>: the declaration
    /// stays.
    /// </summary>
    /// <param name="path">The path of the section, relative to <see cref="Configuration"/> (with ':' separators).</param>
    public void AddDeclarationKey( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _declarationKeys.Add( path );
    }

    /// <summary>
    /// Gets the declaration keys (see <see cref="AddDeclarationKey(string)"/>).
    /// </summary>
    public IReadOnlySet<string> DeclarationKeys => _declarationKeys;

    /// <summary>
    /// Gets the compile time keys declared by <see cref="AddCompileKey(string)"/>.
    /// </summary>
    public IReadOnlyCollection<string> CompileKeys => _compileKeys;

    /// <summary>
    /// Adds a section to the "architecture.md" of the host (written next to its "appsettings.json"): the App described
    /// from its content. The builder writes the App itself (its projects, its type set, its configurable types by
    /// package); the contributors describe what they handle (the party, its features, its clients and their compile time
    /// choices, the real objects), in their order. Never a secret value.
    /// </summary>
    /// <param name="title">The title of the section (a level 2 heading).</param>
    /// <param name="markdown">The content of the section (Markdown, its headings at level 3 or below).</param>
    public void AddArchitecture( string title, string markdown )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( title );
        Throw.CheckNotNullArgument( markdown );
        _architecture.Add( (title, markdown) );
    }

    /// <summary>
    /// Gets the sections added by <see cref="AddArchitecture(string, string)"/>, in their order.
    /// </summary>
    public IReadOnlyList<(string Title, string Markdown)> Architecture => _architecture;

    /// <summary>
    /// Declares that the values at a path are secrets (see <see cref="ConfigurationSecret"/>): their configuration should
    /// be a handle. For the readers that read their keys by hand; the secrets of a configuration model are its
    /// <see cref="ConfigurationSecretValue"/> properties. See <see cref="AppContextConfiguration.CheckSecrets"/>.
    /// </summary>
    /// <param name="path">
    /// The path of the values, relative to <see cref="Configuration"/> (with ':' separators): it may contain the patterns
    /// of the configuration paths (<c>*</c> for any member, <c>[*]</c> for any item).
    /// </param>
    public void AddSecretKey( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _secretKeys.Add( path );
    }

    /// <summary>
    /// Gets the secret keys declared by <see cref="AddSecretKey(string)"/>.
    /// </summary>
    public IReadOnlyCollection<string> SecretKeys => _secretKeys;

    /// <summary>
    /// Declares that the values at a path are "per deployment" (see <see cref="CentralDeployment"/>): each deployment must
    /// write them itself. For the readers that read their keys by hand; a configurable type declares them with
    /// <c>[ConfigurationPerDeployment]</c>.
    /// </summary>
    /// <param name="path">
    /// The path of the values, relative to <see cref="Configuration"/> (with ':' separators): it may contain the patterns
    /// of the configuration paths (<c>*</c> for any member, <c>[*]</c> for any item).
    /// </param>
    public void AddPerDeploymentKey( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _perDeploymentKeys.Add( path );
    }

    /// <summary>
    /// Gets the keys declared by <see cref="AddPerDeploymentKey(string)"/>.
    /// </summary>
    public IReadOnlyCollection<string> PerDeploymentKeys => _perDeploymentKeys;

    /// <summary>
    /// Declares that a property of the parties of a kind is "per deployment" (see <see cref="CentralDeployment"/>): the
    /// "Address" of a remote is <c>AddPerDeploymentPartyKey( "Remote", "Address" )</c>. The property is directly in each
    /// anchor of the kind (and in its fallbacks), not in the section of a feature (this is what
    /// <c>[ConfigurationPerDeployment]</c> declares). The kind must be known (see <see cref="AnchorKinds"/>).
    /// </summary>
    /// <param name="kind">The kind of the anchors (see <see cref="DeclareAnchor"/>).</param>
    /// <param name="path">The path of the property in the party (with ':' separators, patterns allowed).</param>
    public void AddPerDeploymentPartyKey( string kind, string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( kind );
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _perDeploymentPartyKeys.Add( (kind, path) );
    }

    /// <summary>
    /// Gets the keys declared by <see cref="AddPerDeploymentPartyKey(string, string)"/>.
    /// </summary>
    public IReadOnlyCollection<(string Kind, string Path)> PerDeploymentPartyKeys => _perDeploymentPartyKeys;

    sealed class KindPathComparer : IEqualityComparer<(string Kind, string Path)>
    {
        public static readonly KindPathComparer Instance = new();

        public bool Equals( (string Kind, string Path) x, (string Kind, string Path) y )
            => StringComparer.OrdinalIgnoreCase.Equals( x.Kind, y.Kind ) && StringComparer.OrdinalIgnoreCase.Equals( x.Path, y.Path );

        public int GetHashCode( (string Kind, string Path) o )
            => HashCode.Combine( StringComparer.OrdinalIgnoreCase.GetHashCode( o.Kind ), StringComparer.OrdinalIgnoreCase.GetHashCode( o.Path ) );
    }

    /// <summary>
    /// Declares that a key of the <see cref="Configuration"/> is projected in a section of the host's "appsettings.json":
    /// the keys of a party ("FullName", "Local"...) are directly in the App in "ckonf.json", and in the "CK-AppIdentity"
    /// section of the host.
    /// </summary>
    /// <param name="key">The key of the <see cref="Configuration"/>.</param>
    /// <param name="sectionName">The section of the host's configuration.</param>
    public void ProjectInSection( string key, string sectionName )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( key );
        Throw.CheckNotNullOrWhiteSpaceArgument( sectionName );
        if( _projectedSections.TryGetValue( key, out var already ) && !already.Equals( sectionName, StringComparison.OrdinalIgnoreCase ) )
        {
            Throw.InvalidOperationException( $"The key '{key}' of {this} is already projected in the section '{already}'." );
        }
        _projectedSections[key] = sectionName;
    }

    /// <summary>
    /// Gets the keys declared by <see cref="ProjectInSection(string, string)"/> and their section.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProjectedSections => _projectedSections;

    /// <summary>
    /// Projects a value at a path of the host's "appsettings.json" (outside its App's keys): a run time setting that a
    /// contributor deduces. The first part of the path is a root section of the host that can't be a key of the App.
    /// </summary>
    /// <param name="path">The path in the host's configuration (':' separated).</param>
    /// <param name="value">The value.</param>
    public void ProjectValue( string path, string value )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        Throw.CheckNotNullArgument( value );
        if( _projectedValues.TryGetValue( path, out var already ) && already != value )
        {
            Throw.InvalidOperationException( $"The path '{path}' of {this} is already projected with another value." );
        }
        _projectedValues[path] = value;
    }

    /// <summary>
    /// Gets the values projected by <see cref="ProjectValue(string, string)"/>, by path.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProjectedValues => _projectedValues;

    /// <summary>
    /// Gets the entries of the <c>"$LOCK"</c> of this App (removed from its <see cref="Configuration"/>).
    /// </summary>
    public IReadOnlyList<ConfigurationLockEntry> Locks => _locks;

    /// <summary>
    /// Adds an entry of a <c>"$LOCK"</c> of this App. The builder adds the ones of the "ckonf.json"; this is public for
    /// the tests.
    /// </summary>
    /// <param name="entry">The entry.</param>
    public void AddLock( ConfigurationLockEntry entry )
    {
        Throw.CheckNotNullArgument( entry );
        _locks.Add( entry );
    }

    /// <summary>
    /// Declares an anchor: a section of a kind (a party: "Party", "Remote", "OpenedRemoteTemplate"...) whose values may
    /// come from fallback sections (the "Defaults" above a party). A <c>"$LOCK"</c> in an anchor, or in one of its
    /// fallbacks, locks the value of the anchor: its own value, otherwise the one of its first fallback that has it. The
    /// restrictions of the packages (<see cref="ConfigurationLockAttribute"/>) target the anchors by their kinds.
    /// Declaring a path twice adds its kinds. The kinds are declared (see <see cref="AnchorKinds"/>).
    /// </summary>
    /// <param name="path">The path of the anchor, relative to <see cref="Configuration"/>.</param>
    /// <param name="kinds">The kinds of the anchor.</param>
    /// <param name="fallbacks">The fallbacks of the values of the anchor (relative to <see cref="Configuration"/>), the nearest first.</param>
    public void DeclareAnchor( string path, IEnumerable<string> kinds, IEnumerable<string>? fallbacks = null )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        Throw.CheckNotNullArgument( kinds );
        if( _anchors.TryGetValue( path, out var a ) )
        {
            a.AddKinds( kinds );
        }
        else
        {
            _anchors.Add( path, a = new ConfigurationAnchor( path, kinds, fallbacks ) );
        }
        _anchorKinds.UnionWith( a.Kinds );
    }

    /// <summary>
    /// Gets the anchors declared by <see cref="DeclareAnchor(string, IEnumerable{string}, IEnumerable{string}?)"/>.
    /// </summary>
    public IReadOnlyCollection<ConfigurationAnchor> Anchors => _anchors.Values;

    /// <summary>
    /// Declares kinds of anchors, even when the App has no anchor of these kinds (an App without Opened remote template
    /// still knows the kind "OpenedRemoteTemplate"): the builder declares the <see cref="IAppBuilderContributor.AnchorKinds"/>
    /// of its contributors in every App. A restriction that names a kind that is not declared is an error.
    /// </summary>
    /// <param name="kinds">The kinds.</param>
    public void DeclareAnchorKinds( IEnumerable<string> kinds )
    {
        Throw.CheckNotNullArgument( kinds );
        _anchorKinds.UnionWith( kinds );
    }

    /// <summary>
    /// Gets the known kinds of anchors (case insensitive): the ones declared by <see cref="DeclareAnchorKinds"/> and the
    /// ones of the <see cref="Anchors"/>. A restriction by kind (<see cref="ConfigurationLockAttribute"/>, the
    /// kind-and-path form of <see cref="ConfigurationPerDeploymentAttribute"/>, a secret of a model read in anchors)
    /// that names another kind is an error.
    /// </summary>
    public IReadOnlySet<string> AnchorKinds => _anchorKinds;

    // Logs an error when a kind is unknown: a restriction that would apply to nothing, silently (a typo).
    internal bool CheckAnchorKind( IActivityMonitor monitor, string kind, string source )
    {
        if( _anchorKinds.Contains( kind ) ) return true;
        monitor.Error( $"Invalid {source}: the kind of anchors '{kind}' is unknown, no builder contributor declares it (the known kinds of {this} are '{_anchorKinds.Order( StringComparer.OrdinalIgnoreCase ).Concatenate( "', '" )}')." );
        return false;
    }

    /// <summary>
    /// Declares a section that the code reads when the application starts (<see cref="ConfigurationLevel.Init"/>): a
    /// <c>"$LOCK"</c> can restrict its values to <see cref="ConfigurationLevel.Compile"/>. A <c>"$LOCK"</c> on a value
    /// that is in no declared section (and that is not a compile key) is an error.
    /// </summary>
    /// <param name="path">The path of the section, relative to <see cref="Configuration"/>.</param>
    public void DeclareInitSection( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _initSections.Add( path );
    }

    /// <summary>
    /// Gets the sections declared by <see cref="DeclareInitSection(string)"/>.
    /// </summary>
    public IReadOnlyCollection<string> InitSections => _initSections;

    /// <summary>
    /// Declares a value that its code can change while the application runs (<see cref="ConfigurationLevel.Run"/>): a
    /// <c>"$LOCK"</c> can restrict it to <see cref="ConfigurationLevel.Init"/> or <see cref="ConfigurationLevel.Compile"/>.
    /// Its section must be declared (<see cref="DeclareInitSection(string)"/>).
    /// </summary>
    /// <param name="path">The path of the value, relative to <see cref="Configuration"/>.</param>
    public void DeclareRunValue( string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        _runValues.Add( path );
    }

    /// <summary>
    /// Gets the values declared by <see cref="DeclareRunValue(string)"/>.
    /// </summary>
    public IReadOnlyCollection<string> RunValues => _runValues;

    /// <summary>
    /// Gets the keys (relative to <see cref="Configuration"/>) whose values are burnt in the generated code: they are
    /// not written in the host's "appsettings.json".
    /// </summary>
    public IReadOnlyCollection<string> BurntKeys => _burntKeys;

    internal void AddBurntKey( string path ) => _burntKeys.Add( path );

    /// <summary>
    /// Gets the paths, in the host's configuration, of the secret handles of the Compile level
    /// (<c>"&lt;path&gt;:$SECRET"</c>): the build burnt the value of their secret (or left the path of an optional one
    /// absent), the host never resolves them.
    /// </summary>
    public IReadOnlyCollection<string> BurntHandles => _burntHandles;

    internal void AddBurntHandle( string hostPath ) => _burntHandles.Add( hostPath );

    /// <summary>
    /// Gets the path of a key of the <see cref="Configuration"/> in the host's configuration: in its section when its
    /// first segment is projected in one (see <see cref="ProjectInSection(string, string)"/>), otherwise the same path
    /// (a key of a configurable singleton or real object, <c>"X:Y"</c>, included).
    /// </summary>
    /// <param name="path">The path relative to <see cref="Configuration"/>.</param>
    /// <returns>The path in the host's configuration.</returns>
    public string ToHostPath( string path )
    {
        var first = path.Split( ':', 2 )[0];
        return _projectedSections.TryGetValue( first, out var section ) ? $"{section}:{path}" : path;
    }

    /// <inheritdoc />
    public override string ToString() => $"App '{Name}'";
}
