using CK.Core;
using System;
using System.Collections.Generic;

namespace CK.TypeCache;

/// <summary>
/// Extends Type Cache related types.
/// </summary>
public static class CachedTypeExtensions
{
    /// <summary>
    /// Gets the space kinds of a type: the interfaces that extend <see cref="ISpaceKindAttribute"/> and that its own
    /// attributes implement (the attributes of its base types and of its interfaces don't count: each type states its own
    /// spaces). A space kind that extends another one brings it (an Angular type is a TypeScript type).
    /// </summary>
    /// <param name="type">This type.</param>
    /// <returns>The space kinds of the type (empty for a type in no space).</returns>
    public static IReadOnlySet<Type> GetSpaceKinds( this ICachedType type )
    {
        HashSet<Type>? kinds = null;
        foreach( var a in type.AttributesData )
        {
            foreach( var i in a.AttributeType.GetInterfaces() )
            {
                if( i != typeof( ISpaceKindAttribute ) && typeof( ISpaceKindAttribute ).IsAssignableFrom( i ) )
                {
                    (kinds ??= new HashSet<Type>()).Add( i );
                }
            }
        }
        return kinds ?? _noSpaceKinds;
    }

    static readonly IReadOnlySet<Type> _noSpaceKinds = new HashSet<Type>();

    /// <summary>
    /// Computes a set of (AlsoType, SourceType) from this type set. This returns null if this type set is
    /// already complete. The returned dictionary's keys should be added to this set. Some key (discovered
    /// AlsoType) may already exist in this type set.
    /// The SourceType value is the first (random) type that has triggered
    /// the registration of the AlsoType.
    /// </summary>
    /// <param name="typeSet">The initial type set.</param>
    /// <returns>A set of (AlsoType, SourceType) or null if this set is complete.</returns>
    public static Dictionary<ICachedType, ICachedType>? GetRegisterAlsoTypesClosure( this IReadOnlySet<ICachedType> typeSet )
    {
        return GetRegisterAlsoTypesClosure( typeSet, typeSet.Contains );
    }

    /// <summary>
    /// Implementation of <see cref="GetRegisterAlsoTypesClosure(IReadOnlySet{ICachedType})"/> that decomposes the set and
    /// the contains predicate so this can be used on any set implementations.
    /// </summary>
    /// <param name="types">The set of types to consider.</param>
    /// <param name="contains">The predicate that checks the type inclusion in the <paramref name="types"/>.</param>
    /// <returns>A set of (AlsoType, SourceType) or null if this set is complete.</returns>
    public static Dictionary<ICachedType, ICachedType>? GetRegisterAlsoTypesClosure( IEnumerable<ICachedType> types, Func<ICachedType,bool> contains )
    {
        Throw.CheckNotNullArgument( types );
        Throw.CheckNotNullArgument( contains );
        Dictionary<ICachedType, ICachedType>? result = null;
        foreach( var type in types )
        {
            foreach( var a in type.AlsoRegisterTypes )
            {
                // If the type set already contains the also type, it has been or will be handled by the enumeration.
                // This avoids creating a useless result on an already complete set and kindly
                // handle stupid auto references.
                if( !contains( a ) )
                {
                    result ??= new Dictionary<ICachedType, ICachedType>();
                    if( result.TryAdd( a, type ) )
                    {
                        // We cannot exploit the initial typeSet here: the result must contain
                        // the already processed source type as keys otherwise we'll miss also types.
                        AppendClosure( a, result );
                    }
                }
            }
        }
        return result;

        static void AppendClosure( ICachedType type, Dictionary<ICachedType, ICachedType> result )
        {
            foreach( var a in type.AlsoRegisterTypes )
            {
                if( result.TryAdd( a, type ) )
                {
                    AppendClosure( a, result );
                }
            }
        }

    }
}
