using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CK.Setup;

/// <summary>
/// The kind of a <see cref="ConfigurableType"/>.
/// </summary>
public enum ConfigurableTypeKind
{
    /// <summary>
    /// A configurable real object (<see cref="IConfigurableRealObject"/>, <see cref="ConfigurableRealObjectAttribute"/>):
    /// its section is a root key of its AppContext.
    /// </summary>
    RealObject,

    /// <summary>
    /// A configurable singleton (<see cref="IConfigurableSingletonAutoService"/>, <see cref="ConfigurableSingletonAttribute"/>):
    /// its section is a root key of its App.
    /// </summary>
    Singleton
}

/// <summary>
/// A configurable real object or a configurable singleton of a type set (the configurable types without an activation,
/// see <see cref="IConfigurableTypeAttribute"/>): its section name, the class that declares it and its most specialized
/// type in the set (its model). The configurable packages (the features of a party, their options) are handled by the
/// engine of their model.
/// </summary>
public sealed class ConfigurableType
{
    internal ConfigurableType( ConfigurableTypeKind kind, string name, Type decoratedType, Type type )
    {
        Kind = kind;
        Name = name;
        DecoratedType = decoratedType;
        Type = type;
    }

    /// <summary>
    /// Gets the kind: a configurable real object or a configurable singleton.
    /// </summary>
    public ConfigurableTypeKind Kind { get; }

    /// <summary>
    /// Gets the name of the section: a root key of the AppContext for a real object, of the App for a singleton, and the
    /// same root key in the configuration of the host.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the class that carries the <see cref="ConfigurableRealObjectAttribute"/> or the
    /// <see cref="ConfigurableSingletonAttribute"/> (the base of its specializations).
    /// </summary>
    public Type DecoratedType { get; }

    /// <summary>
    /// Gets the most specialized type in the type set: the only leaf class derived from (or equal to) the
    /// <see cref="DecoratedType"/>. It is the model of the section in this type set.
    /// </summary>
    public Type Type { get; }

    /// <inheritdoc />
    public override string ToString() => $"{(Kind == ConfigurableTypeKind.RealObject ? "real object" : "singleton")} '{Name}' ('{Type.ToCSharpName()}')";
}

/// <summary>
/// Finds the configurable real objects and the configurable singletons of a type set and checks their rules, for the
/// App builder, the engine and the tools: the rules are written once.
/// <list type="bullet">
///   <item>A class that carries <see cref="ConfigurableRealObjectAttribute"/> is an <see cref="IConfigurableRealObject"/>,
///   a class that carries <see cref="ConfigurableSingletonAttribute"/> is an <see cref="IConfigurableSingletonAutoService"/>,
///   and a concrete class that is one of them carries its attribute: one without the other is an error.</item>
///   <item>The name is read on the base that declares it: a specialization that declares the attribute again is an error.
///   The name is an identifier (see <see cref="IsValidName(string?)"/>), unique in the set among both kinds (case
///   insensitive), and it can't be a structural key (see <see cref="AppContextConfiguration.StructuralKeys"/>,
///   <see cref="AppContextConfiguration.AppStructuralKeys"/> and <see cref="AppContextConfiguration.HostKeys"/>).</item>
///   <item>Its most specialized type is the only leaf class of the set derived from the decorated class (two leaves are an
///   error: in a type set of the whole AppContext, the leaves of the Apps of a real object must be on one chain of
///   specializations). It must be concrete, with a public parameterless constructor: it is instantiated.</item>
/// </list>
/// </summary>
public static class ConfigurableTypes
{
    /// <summary>
    /// Gets whether a string is a valid configuration name (see <see cref="IConfigurableTypeAttribute.Name"/>): an
    /// identifier made of letters, digits and dots that starts with a letter (and doesn't end with a dot, without
    /// consecutive dots). The names are compared case insensitively.
    /// </summary>
    /// <param name="name">The name to check.</param>
    /// <returns>True if it is valid.</returns>
    public static bool IsValidName( string? name )
    {
        if( string.IsNullOrEmpty( name ) || !char.IsAsciiLetter( name[0] ) || name[^1] == '.' ) return false;
        foreach( var c in name )
        {
            if( !char.IsAsciiLetterOrDigit( c ) && c != '.' ) return false;
        }
        return !name.Contains( ".." );
    }

    /// <summary>
    /// Collects the configurable real objects and the configurable singletons of a set of types (the configured types of
    /// an App, or of all the Apps of an AppContext).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="types">The types of the set.</param>
    /// <param name="configurableTypes">The configurable types of the set, ordered by their name.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryCollect( IActivityMonitor monitor, IEnumerable<Type> types, out IReadOnlyList<ConfigurableType> configurableTypes )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( types );
        var set = types.Where( t => t.IsClass ).Distinct().ToList();
        var decorated = new Dictionary<Type, ConfigurableTypeKind>();
        var reported = new HashSet<Type>();
        bool success = true;
        foreach( var t in set )
        {
            bool isRealObject = t.IsDefined( typeof( ConfigurableRealObjectAttribute ), inherit: true );
            bool isSingleton = t.IsDefined( typeof( ConfigurableSingletonAttribute ), inherit: true );
            if( !isRealObject && !isSingleton )
            {
                // A concrete class that is a configurable type by its interface names its section.
                if( !t.IsAbstract )
                {
                    if( typeof( IConfigurableRealObject ).IsAssignableFrom( t ) )
                    {
                        monitor.Error( $"'{t.ToCSharpName()}' is a configurable real object (IConfigurableRealObject) without a name: [ConfigurableRealObject( \"Name\" )] must name its section." );
                        success = false;
                    }
                    else if( typeof( IConfigurableSingletonAutoService ).IsAssignableFrom( t ) )
                    {
                        monitor.Error( $"'{t.ToCSharpName()}' is a configurable singleton (IConfigurableSingletonAutoService) without a name: [ConfigurableSingleton( \"Name\" )] must name its section." );
                        success = false;
                    }
                }
                continue;
            }
            if( isRealObject && isSingleton )
            {
                if( reported.Add( t ) )
                {
                    monitor.Error( $"'{t.ToCSharpName()}' is declared as a configurable real object and as a configurable singleton: a type has at most one configurable type attribute." );
                    success = false;
                }
                continue;
            }
            var attributeType = isRealObject ? typeof( ConfigurableRealObjectAttribute ) : typeof( ConfigurableSingletonAttribute );
            // The classes that declare the attribute, from the most specialized one: the topmost one names the section.
            var declarers = new List<Type>();
            for( var b = t; b != null; b = b.BaseType )
            {
                if( b.IsDefined( attributeType, inherit: false ) ) declarers.Add( b );
            }
            var top = declarers[^1];
            for( int i = 0; i < declarers.Count - 1; ++i )
            {
                if( !reported.Add( declarers[i] ) ) continue;
                monitor.Error( $"'{declarers[i].ToCSharpName()}' declares {Declaration( declarers[i] )} but it specializes '{top.ToCSharpName()}' that declares {Declaration( top )}: a specialization keeps the name of its base, it can't declare it again." );
                success = false;
            }
            decorated[top] = isRealObject ? ConfigurableTypeKind.RealObject : ConfigurableTypeKind.Singleton;
        }
        var result = new List<ConfigurableType>();
        var names = new Dictionary<string, Type>( StringComparer.OrdinalIgnoreCase );
        foreach( var (d, kind) in decorated.OrderBy( kv => kv.Key.FullName, StringComparer.Ordinal ) )
        {
            var name = GetName( d );
            var attribute = $"{Declaration( d )} on '{d.ToCSharpName()}'";
            if( !IsValidName( name ) )
            {
                monitor.Error( $"Invalid {attribute}: the name is the key of its section, an identifier (letters, digits and dots, starting with a letter)." );
                success = false;
                continue;
            }
            if( kind == ConfigurableTypeKind.RealObject && !typeof( IConfigurableRealObject ).IsAssignableFrom( d ) )
            {
                monitor.Error( $"Invalid {attribute}: a configurable real object is an IConfigurableRealObject (a real object that is its own configuration model)." );
                success = false;
                continue;
            }
            if( kind == ConfigurableTypeKind.Singleton && !typeof( IConfigurableSingletonAutoService ).IsAssignableFrom( d ) )
            {
                monitor.Error( $"Invalid {attribute}: a configurable singleton is an IConfigurableSingletonAutoService (a singleton auto service that is its own configuration model)." );
                success = false;
                continue;
            }
            var reserved = AppContextConfiguration.AppStructuralKeys.Contains( name )
                            ? "a structural key of an App"
                            : AppContextConfiguration.HostKeys.Contains( name )
                                ? "a key that the host reads"
                                : kind == ConfigurableTypeKind.RealObject && AppContextConfiguration.StructuralKeys.Contains( name )
                                    ? "a structural key of an AppContext"
                                    : null;
            if( reserved != null )
            {
                monitor.Error( $"Invalid {attribute}: '{name}' is {reserved}." );
                success = false;
                continue;
            }
            if( names.TryGetValue( name, out var other ) )
            {
                monitor.Error( $"The configurable type name '{name}' is declared by '{other.ToCSharpName()}' and '{d.ToCSharpName()}': a name is unique (the configurable real objects and the configurable singletons share the root of the host's configuration)." );
                success = false;
                continue;
            }
            names.Add( name, d );
            var leaves = set.Where( t => d.IsAssignableFrom( t ) && !set.Any( o => o != t && t.IsAssignableFrom( o ) ) ).ToList();
            if( leaves.Count == 0 ) continue;
            var what = kind == ConfigurableTypeKind.RealObject ? "configurable real object" : "configurable singleton";
            if( leaves.Count > 1 )
            {
                var chain = kind == ConfigurableTypeKind.RealObject
                                ? "Its specializations must be on one chain (in an AppContext, the specializations of its Apps too)."
                                : "Its specializations must be on one chain.";
                monitor.Error( $"The {what} '{name}' ('{d.ToCSharpName()}') has {leaves.Count} most specialized types: '{leaves.Select( l => l.ToCSharpName() ).Order( StringComparer.Ordinal ).Concatenate( "', '" )}'. {chain}" );
                success = false;
                continue;
            }
            if( leaves[0].IsAbstract )
            {
                monitor.Error( $"The {what} '{name}' ('{leaves[0].ToCSharpName()}') is abstract: a {what} must be a concrete class." );
                success = false;
                continue;
            }
            if( leaves[0].GetConstructor( Type.EmptyTypes ) == null )
            {
                monitor.Error( $"The {what} '{name}' ('{leaves[0].ToCSharpName()}') must have a public parameterless constructor: it is a dependency-free configuration object." );
                success = false;
                continue;
            }
            result.Add( new ConfigurableType( kind, name, d, leaves[0] ) );
        }
        result.Sort( ( a, b ) => StringComparer.OrdinalIgnoreCase.Compare( a.Name, b.Name ) );
        configurableTypes = result;
        return success;
    }

    static string GetName( Type t ) => t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.Name ?? "";

    static string Declaration( Type t ) => t.IsDefined( typeof( ConfigurableRealObjectAttribute ), inherit: false )
                                            ? $"[ConfigurableRealObject( \"{GetName( t )}\" )]"
                                            : $"[ConfigurableSingleton( \"{GetName( t )}\" )]";
}
