using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace CK.Setup;

/// <summary>
/// A named set of types of a BinPath, computed inside its parent (the <see cref="Parent"/> set, or the BinPath): see
/// <see cref="BinPathConfiguration.TypeSets"/>. A set holds membership only (no service kind: the kinds are a setting of
/// the BinPath's own types).
/// <list type="bullet">
///   <item>
///   Its packages (the concrete <c>IResourceGroup</c>) are the closure of its roots (their required relations) among the
///   packages of its parent minus its <see cref="ExcludedTypes"/>. The roots are the packages of its <see cref="Types"/>,
///   the types of its <see cref="Assemblies"/> that are in the spaces of its configurable roots, and its configurable
///   roots (see <see cref="DeclaredKeys"/>). Only the first two restrict the set: without them, it has all the packages
///   of its parent.
///   </item>
///   <item>
///   Its other types are the ones of its parent minus its <see cref="ExcludedTypes"/>. A set with configurable roots
///   (its <see cref="RootSectionKind"/>: a client) has only the ones of its <see cref="Types"/>: the services and the real
///   objects of its parent are not its own.
///   </item>
///   <item>The <c>[AlsoRegisterType]</c> of its members are members.</item>
///   <item>
///   Its <see cref="Types"/> and its roots propagate upward: they are types of the BinPath and roots of its parent.
///   </item>
/// </list>
/// A local party, a client of a party: each one has its set (the structure of an application is compile time).
/// The configuration names of the configurable types (<c>IConfigurableTypeAttribute</c>) are the keys of their
/// sections: a set may read its declared keys (<see cref="ReadDeclaredKeys"/>), its configurable roots (a client: its
/// declared features and their enabled options). They never bring a type in the BinPath.
/// </summary>
public sealed class TypeSetConfiguration
{
    readonly string _name;
    readonly HashSet<Type> _types;
    readonly HashSet<Type> _excludedTypes;
    readonly HashSet<string> _assemblies;
    readonly Dictionary<string, bool> _declaredKeys;

    static readonly XName xRootSectionKind = XNamespace.None + "RootSectionKind";
    static readonly XName xDeclaredKeys = XNamespace.None + "DeclaredKeys";
    static readonly XName xKey = XNamespace.None + "Key";
    static readonly XName xValue = XNamespace.None + "Value";

    /// <summary>
    /// Initializes a new empty set.
    /// </summary>
    /// <param name="name">The name of the set: unique in its BinPath.</param>
    public TypeSetConfiguration( string name )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( name );
        _name = name;
        _types = new HashSet<Type>();
        _excludedTypes = new HashSet<Type>();
        _assemblies = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        _declaredKeys = new Dictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
    }

    internal TypeSetConfiguration( XElement e )
    {
        _name = (string)e.AttributeRequired( EngineConfiguration.xName );
        Parent = (string?)e.Attribute( EngineConfiguration.xParent );
        _types = new HashSet<Type>( EngineConfiguration.TypesFromXml( e, EngineConfiguration.xTypes, EngineConfiguration.xType ) );
        _excludedTypes = new HashSet<Type>( EngineConfiguration.TypesFromXml( e, EngineConfiguration.xExcludedTypes, EngineConfiguration.xType ) );
        _assemblies = new HashSet<string>( e.Elements( EngineConfiguration.xAssemblies ).Elements( EngineConfiguration.xAssembly ).Select( a => a.Value ),
                                           StringComparer.OrdinalIgnoreCase );
        RootSectionKind = (string?)e.Attribute( xRootSectionKind );
        _declaredKeys = e.Elements( xDeclaredKeys ).Elements( xKey )
                         .ToDictionary( k => (string)k.AttributeRequired( EngineConfiguration.xName ), k => (bool)k.AttributeRequired( xValue ), StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Gets the keys of a section that are a type set: "Types" and "ExcludedTypes" (case insensitive). A set owns them:
    /// they are compile time keys, the run time ignores them.
    /// </summary>
    public static IReadOnlySet<string> Keys { get; } = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { "Types", "ExcludedTypes" };

    /// <summary>
    /// Reads a set from the <see cref="Keys"/> of a section (a client's section): each one is a
    /// type name or a list of type names (assembly qualified). The other keys of the section are not the set's: they are
    /// ignored. The exclusions apply downward: a type that the <paramref name="parent"/> excludes can't be added, and the
    /// exclusions of the parent are the ones of this set.
    /// </summary>
    /// <param name="monitor">The monitor that logs the errors.</param>
    /// <param name="name">The name of the set.</param>
    /// <param name="section">The section that holds the <see cref="Keys"/>.</param>
    /// <param name="parent">The parent set (its <see cref="Parent"/> is not set by this method), if any.</param>
    /// <returns>The set or null on error.</returns>
    public static TypeSetConfiguration? TryRead( IActivityMonitor monitor,
                                                 string name,
                                                 ImmutableConfigurationSection section,
                                                 TypeSetConfiguration? parent = null )
    {
        var set = new TypeSetConfiguration( name );
        bool success = true;
        foreach( var key in Keys )
        {
            var list = section.TryGetSection( key );
            if( list == null ) continue;
            var target = key == "Types" ? set._types : set._excludedTypes;
            IEnumerable<ImmutableConfigurationSection> items = list.Value != null ? [list] : list.GetChildren();
            foreach( var item in items )
            {
                var typeName = item.Value;
                if( string.IsNullOrWhiteSpace( typeName ) )
                {
                    monitor.Error( $"\"{item.Path}\" must be a type name (assembly qualified)." );
                    success = false;
                    continue;
                }
                // "*, Assembly": the types of the assembly in the spaces of the configurable roots (see Assemblies).
                int comma = typeName.IndexOf( ',' );
                if( comma > 0 && typeName[..comma].Trim() == "*" )
                {
                    var assembly = typeName[(comma + 1)..].Trim();
                    if( key != "Types" || assembly.Length == 0 )
                    {
                        monitor.Error( $"\"{item.Path}\": '{typeName}' is not valid here: a set accepts \"*, Assembly\" in its \"Types\" only." );
                        success = false;
                    }
                    else
                    {
                        set._assemblies.Add( assembly );
                    }
                    continue;
                }
                var type = SimpleTypeFinder.WeakResolver( typeName, throwOnError: false );
                if( type == null )
                {
                    monitor.Error( $"Unable to find the type '{typeName}' of \"{item.Path}\"." );
                    success = false;
                    continue;
                }
                target.Add( type );
            }
        }
        if( parent != null )
        {
            foreach( var t in set._types.Where( parent._excludedTypes.Contains ) )
            {
                monitor.Error( $"The type set '{name}' (\"{section.Path}\") adds the type '{t:N}' that its parent '{parent.Name}' excludes: the exclusions apply downward." );
                success = false;
            }
            set._excludedTypes.UnionWith( parent._excludedTypes );
        }
        return success ? set : null;
    }

    /// <summary>
    /// Reads the declared keys of a section (see <see cref="DeclaredKeys"/>): its keys that are not the set's
    /// (<see cref="Keys"/>) written <c>true</c>, <c>false</c> or as a section, and the keys of such a section written the
    /// same way (their options). The other values (a number, a string) declare nothing: they are ignored.
    /// </summary>
    /// <param name="section">The section of the scope (a client's section).</param>
    /// <param name="sectionKind">The section kind of the configurable roots (<c>IConfigurableTypeAttribute.ParentSectionKind</c>: "Client").</param>
    public void ReadDeclaredKeys( ImmutableConfigurationSection section, string sectionKind )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( sectionKind );
        RootSectionKind = sectionKind;
        foreach( var c in section.GetChildren() )
        {
            if( Keys.Contains( c.Key ) || ReadDeclaration( c ) is not bool declared ) continue;
            _declaredKeys[c.Key] = declared;
            if( c.Value != null ) continue;
            foreach( var o in c.GetChildren() )
            {
                if( ReadDeclaration( o ) is bool option ) _declaredKeys[$"{c.Key}:{o.Key}"] = option;
            }
        }

        static bool? ReadDeclaration( ImmutableConfigurationSection s )
        {
            if( s.Value == null ) return s.HasChildren ? true : null;
            return bool.TryParse( s.Value, out var b ) ? b : null;
        }
    }

    /// <summary>
    /// Gets the name of this set: unique in its BinPath.
    /// </summary>
    public string Name => _name;

    /// <summary>
    /// Gets or sets the name of the parent set of this one (the party of a client): this set is computed inside it (its
    /// closure is resolved among its members). Null when the parent is the BinPath.
    /// </summary>
    public string? Parent { get; set; }

    /// <summary>
    /// Gets the types that this set adds: they are members of this set and of the BinPath. Its packages are roots of
    /// the set.
    /// </summary>
    public HashSet<Type> Types => _types;

    /// <summary>
    /// Gets the types of the parent that are not members of this set, with everything that is one of them (see
    /// <see cref="TypeExclusion"/>).
    /// </summary>
    public HashSet<Type> ExcludedTypes => _excludedTypes;

    /// <summary>
    /// Gets the assemblies of the <c>"*, Assembly"</c> entries of its <see cref="Types"/>: each one brings the types of
    /// the assembly that are in the spaces of the configurable roots of the set (<c>IConfigurableTypeAttribute.Space</c>),
    /// as roots. A set without a space brings none of them.
    /// </summary>
    public HashSet<string> Assemblies => _assemblies;

    /// <summary>
    /// Gets or sets the section kind of the configurable roots of this set (<c>IConfigurableTypeAttribute.ParentSectionKind</c>:
    /// "Client"). Null: the set has no configurable roots.
    /// </summary>
    public string? RootSectionKind { get; set; }

    /// <summary>
    /// Gets the declared keys of the section of the set (see <see cref="ReadDeclaredKeys"/>): <c>"Key"</c> for a
    /// configurable package of the <see cref="RootSectionKind"/>, <c>"Key:Option"</c> for an option of it, with the value
    /// that declares it (true) or turns it off (false). The engine resolves them among the configurable types of the
    /// BinPath: a declared package is a root of the set, and so are its options declared true or opt-out and not
    /// turned off. A key that names no configurable type is ignored.
    /// </summary>
    public Dictionary<string, bool> DeclaredKeys => _declaredKeys;

    /// <summary>
    /// Creates a xml element from this set.
    /// </summary>
    /// <returns>A new element.</returns>
    public XElement ToXml()
    {
        return new XElement( EngineConfiguration.xTypeSet,
                             new XAttribute( EngineConfiguration.xName, _name ),
                             Parent != null ? new XAttribute( EngineConfiguration.xParent, Parent ) : null,
                             _types.Count > 0 ? EngineConfiguration.ToXml( EngineConfiguration.xTypes, EngineConfiguration.xType, _types ) : null,
                             _excludedTypes.Count > 0 ? EngineConfiguration.ToXml( EngineConfiguration.xExcludedTypes, EngineConfiguration.xType, _excludedTypes ) : null,
                             _assemblies.Count > 0
                                ? new XElement( EngineConfiguration.xAssemblies,
                                                _assemblies.Order( StringComparer.OrdinalIgnoreCase ).Select( a => new XElement( EngineConfiguration.xAssembly, a ) ) )
                                : null,
                             RootSectionKind != null ? new XAttribute( xRootSectionKind, RootSectionKind ) : null,
                             _declaredKeys.Count > 0
                                ? new XElement( xDeclaredKeys,
                                                _declaredKeys.OrderBy( k => k.Key, StringComparer.OrdinalIgnoreCase )
                                                             .Select( k => new XElement( xKey, new XAttribute( EngineConfiguration.xName, k.Key ), new XAttribute( xValue, k.Value ) ) ) )
                                : null );
    }

    /// <summary>
    /// Gets whether this set has the same name and content as another one.
    /// </summary>
    /// <param name="other">The other set.</param>
    /// <returns>True when they are equal.</returns>
    public bool SetEquals( TypeSetConfiguration other ) => _name == other._name
                                                           && Parent == other.Parent
                                                           && _types.SetEquals( other._types )
                                                           && _excludedTypes.SetEquals( other._excludedTypes )
                                                           && _assemblies.SetEquals( other._assemblies )
                                                           && string.Equals( RootSectionKind, other.RootSectionKind, StringComparison.Ordinal )
                                                           && _declaredKeys.Count == other._declaredKeys.Count
                                                           && _declaredKeys.All( kv => other._declaredKeys.TryGetValue( kv.Key, out var v ) && v == kv.Value );

    /// <summary>
    /// Gets a hash code of the name and the content of this set (see <see cref="SetEquals(TypeSetConfiguration)"/>).
    /// </summary>
    /// <returns>The hash code.</returns>
    public int GetContentHashCode()
    {
        int h = HashCode.Combine( _name, Parent );
        foreach( var t in _types ) h ^= t.GetHashCode();
        foreach( var t in _excludedTypes ) h ^= ~t.GetHashCode();
        foreach( var a in _assemblies ) h ^= StringComparer.OrdinalIgnoreCase.GetHashCode( a );
        foreach( var (k, v) in _declaredKeys ) h ^= HashCode.Combine( StringComparer.OrdinalIgnoreCase.GetHashCode( k ), v );
        return h;
    }

    /// <summary>
    /// Returns "TypeSet 'Name'".
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString() => $"TypeSet '{_name}'";
}
