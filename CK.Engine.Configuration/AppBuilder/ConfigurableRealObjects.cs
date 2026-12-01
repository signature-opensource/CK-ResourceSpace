using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CK.Setup;

/// <summary>
/// A configurable real object of a type set (see <see cref="ConfigurableRealObjectAttribute"/>): its section name, the
/// class that declares it and its most specialized type in the set (its model).
/// </summary>
public sealed class ConfigurableRealObject
{
    internal ConfigurableRealObject( string name, Type decoratedType, Type type )
    {
        Name = name;
        DecoratedType = decoratedType;
        Type = type;
    }

    /// <summary>
    /// Gets the name of the section: the key of the real object in the <c>"RealObjects"</c> of the AppContext
    /// (<see cref="AppContextConfiguration.RealObjectsKey"/>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the class that carries the <see cref="ConfigurableRealObjectAttribute"/> (the base of its specializations).
    /// </summary>
    public Type DecoratedType { get; }

    /// <summary>
    /// Gets the most specialized type of the real object in the type set: the only leaf class derived from (or equal to)
    /// the <see cref="DecoratedType"/>. It is the model of the section in this type set.
    /// </summary>
    public Type Type { get; }

    /// <summary>
    /// Gets the path of the section, relative to the root of the AppContext (and to the root of the host's
    /// configuration): <c>"RealObjects:{Name}"</c>.
    /// </summary>
    public string SectionPath => $"{AppContextConfiguration.RealObjectsKey}:{Name}";

    /// <inheritdoc />
    public override string ToString() => $"real object '{Name}' ('{Type.ToCSharpName()}')";
}

/// <summary>
/// Finds the configurable real objects of a type set (see <see cref="ConfigurableRealObjectAttribute"/>) and checks their
/// rules, for the App builder, the engine and the tools: the rules are written once.
/// <list type="bullet">
///   <item>The class that declares the attribute is a real object (<see cref="IRealObject"/>) and a configuration model
///   (<see cref="IConfigurationModel"/>).</item>
///   <item>The name is read on the base that declares it: a specialization that declares the attribute again is an error.
///   The name is a key (not empty, without ':') unique in the set (case insensitive).</item>
///   <item>Its most specialized type is the only leaf class of the set derived from the decorated class (two leaves are an
///   error: in a type set of the whole AppContext, the leaves of its Apps must be on one chain of specializations). It must
///   be concrete: it is instantiated (an abstract one is an error, for now).</item>
/// </list>
/// </summary>
public static class ConfigurableRealObjects
{
    /// <summary>
    /// Collects the configurable real objects of a set of types (the configured types of an App, or of all the Apps of an
    /// AppContext).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="types">The types of the set.</param>
    /// <param name="realObjects">The configurable real objects of the set, ordered by their name.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryCollect( IActivityMonitor monitor, IEnumerable<Type> types, out IReadOnlyList<ConfigurableRealObject> realObjects )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( types );
        var set = types.Where( t => t.IsClass ).Distinct().ToList();
        var decorated = new HashSet<Type>();
        var reported = new HashSet<Type>();
        bool success = true;
        foreach( var t in set )
        {
            if( !t.IsDefined( typeof( ConfigurableRealObjectAttribute ), inherit: true ) ) continue;
            // The classes that declare the attribute, from the most specialized one: the topmost one names the section.
            var declarers = new List<Type>();
            for( var b = t; b != null; b = b.BaseType )
            {
                if( b.IsDefined( typeof( ConfigurableRealObjectAttribute ), inherit: false ) ) declarers.Add( b );
            }
            var top = declarers[^1];
            for( int i = 0; i < declarers.Count - 1; ++i )
            {
                if( !reported.Add( declarers[i] ) ) continue;
                monitor.Error( $"'{declarers[i].ToCSharpName()}' declares [ConfigurableRealObject( \"{GetName( declarers[i] )}\" )] but it specializes '{top.ToCSharpName()}' that declares [ConfigurableRealObject( \"{GetName( top )}\" )]: a specialization keeps the name of its base, it can't declare it again." );
                success = false;
            }
            decorated.Add( top );
        }
        var result = new List<ConfigurableRealObject>();
        var names = new Dictionary<string, Type>( StringComparer.OrdinalIgnoreCase );
        foreach( var d in decorated.OrderBy( d => d.FullName, StringComparer.Ordinal ) )
        {
            var name = GetName( d );
            var attribute = $"[ConfigurableRealObject( \"{name}\" )] on '{d.ToCSharpName()}'";
            if( string.IsNullOrWhiteSpace( name ) || name.Contains( ':' ) )
            {
                monitor.Error( $"Invalid {attribute}: the name is a key of the \"{AppContextConfiguration.RealObjectsKey}\" of the AppContext (not empty, without ':')." );
                success = false;
                continue;
            }
            if( !typeof( IRealObject ).IsAssignableFrom( d ) || !typeof( IConfigurationModel ).IsAssignableFrom( d ) )
            {
                monitor.Error( $"Invalid {attribute}: a configurable real object is a real object (IRealObject) that is its own configuration model (IConfigurationModel)." );
                success = false;
                continue;
            }
            if( names.TryGetValue( name, out var other ) )
            {
                monitor.Error( $"The configurable real object name '{name}' is declared by '{other.ToCSharpName()}' and '{d.ToCSharpName()}': a name is unique." );
                success = false;
                continue;
            }
            names.Add( name, d );
            var leaves = set.Where( t => d.IsAssignableFrom( t ) && !set.Any( o => o != t && t.IsAssignableFrom( o ) ) ).ToList();
            if( leaves.Count == 0 ) continue;
            if( leaves.Count > 1 )
            {
                monitor.Error( $"The configurable real object '{name}' ('{d.ToCSharpName()}') has {leaves.Count} most specialized types: '{leaves.Select( l => l.ToCSharpName() ).Order( StringComparer.Ordinal ).Concatenate( "', '" )}'. Its specializations must be on one chain (in an AppContext, the specializations of its Apps too)." );
                success = false;
                continue;
            }
            if( leaves[0].IsAbstract )
            {
                monitor.Error( $"The configurable real object '{name}' ('{leaves[0].ToCSharpName()}') is abstract: a configurable real object must be a concrete class." );
                success = false;
                continue;
            }
            result.Add( new ConfigurableRealObject( name, d, leaves[0] ) );
        }
        result.Sort( ( a, b ) => StringComparer.OrdinalIgnoreCase.Compare( a.Name, b.Name ) );
        realObjects = result;
        return success;
    }

    static string GetName( Type t ) => t.GetCustomAttribute<ConfigurableRealObjectAttribute>( inherit: false )?.Name ?? "";
}
