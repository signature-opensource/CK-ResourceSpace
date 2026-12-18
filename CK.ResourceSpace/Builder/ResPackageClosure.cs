using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Core;

using Ref = ResPackageDescriptor.Ref;

/// <summary>
/// Computes the packages that a <see cref="ResSpace"/> keeps from a set of candidate typed packages, before any
/// <see cref="ResPackageDescriptor"/> is created: only the types (their attributes and their mappings, see
/// <see cref="ICachedType.TryGetMapping(IActivityMonitor, out CachedTypeMapping?)"/>) are read.
/// <para>
/// When the candidates are registered with the roots as required and the other ones as optional, the ResSpace keeps
/// exactly this closure (provided that no relation and no name mapping is added to the descriptors by code):
/// <list type="bullet">
///     <item>The roots are kept.</item>
///     <item>
///     The required references of a kept package (its <see cref="ResPackageDescriptor.Package"/>, Requires, RequiredBy,
///     Children, Groups and its <see cref="ICachedType.AlsoRegisterTypes"/> that are resource groups: the other ones are
///     registered for other engines) are kept. This is "forward only": a package that declares a RequiredBy or a Groups
///     to a kept package is not kept because of it.
///     </item>
///     <item>
///     The optional references ([Optional...] variants, and the <see cref="ICachedType.OptionalAlsoRegisterTypes"/>) never
///     keep a package.
///     </item>
///     <item>A reference to a multiple abstraction never keeps a package.</item>
///     <item>
///     A required reference to a single abstraction keeps its implementation: the only root candidate that implements it,
///     otherwise the only candidate that implements it. When the caller says that the abstraction is not unique in this
///     closure (the isUnique predicate of <see cref="Compute"/>), all its root implementations are kept.
///     </item>
///     <item>
///     A single abstraction has at most one kept implementation, unless the caller says it is not unique in this closure:
///     the scopes in which an abstraction is unique are known by the code that uses the closure, not by the type model.
///     </item>
///     <item>A required reference that cannot be resolved among the candidates is an error.</item>
///     <item>
///     A reference to a type that is not compatible (see <see cref="IResPackageDescriptorResolver.IsCompatible(ICachedType)"/>)
///     is ignored, and a candidate that is not compatible is an error.
///     </item>
/// </list>
/// </para>
/// </summary>
public static class ResPackageClosure
{
    /// <summary>
    /// Computes the closure.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="typeCache">The type cache.</param>
    /// <param name="candidates">The candidate typed packages.</param>
    /// <param name="isRoot">Whether a candidate is a root (registered as required).</param>
    /// <param name="isCompatible">
    /// The type compatibility rule of the space (see <see cref="IResPackageDescriptorResolver.IsCompatible(ICachedType)"/>).
    /// Defaults to every type being compatible.
    /// </param>
    /// <param name="isUnique">
    /// Whether a single abstraction is unique in this closure. When false (the closure covers several scopes in which it
    /// is unique: each client of a party can have its implementation), a required reference to it keeps all its root
    /// implementations (when there is none, the only candidate that implements it) and the kept packages may contain more
    /// than one implementation of it: its uniqueness is checked by the caller, in each of its scopes.
    /// Defaults to every single abstraction being unique.
    /// </param>
    /// <returns>The kept packages or null on error.</returns>
    public static HashSet<ICachedType>? Compute( IActivityMonitor monitor,
                                                 GlobalTypeCache typeCache,
                                                 IEnumerable<ICachedType> candidates,
                                                 Func<ICachedType, bool> isRoot,
                                                 Func<ICachedType, bool>? isCompatible = null,
                                                 Func<ICachedType, bool>? isUnique = null )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( typeCache );
        Throw.CheckNotNullArgument( candidates );
        Throw.CheckNotNullArgument( isRoot );

        var state = new State( typeCache, isCompatible, isUnique );
        var resourceGroup = typeof( IResourceGroup );
        foreach( var c in candidates )
        {
            if( !state.IsCompatible( c ) )
            {
                monitor.Error( $"Candidate package '{c.CSharpName}' is not compatible with this space (see IResPackageDescriptorResolver.IsCompatible)." );
                state.Success = false;
                continue;
            }
            if( !c.TryGetMapping( monitor, out var mapping ) )
            {
                state.Success = false;
                continue;
            }
            if( mapping.IsKey )
            {
                monitor.Error( $"Type '{c.CSharpName}' is an abstraction (it has a {mapping.Cardinality} mapping): it cannot be a package." );
                state.Success = false;
            }
            else if( !state.Index.TryAdd( c, c ) )
            {
                monitor.Error( $"Duplicate candidate package '{c.CSharpName}'." );
                state.Success = false;
            }
            else if( !state.Index.TryAdd( c.Type.FullName!, c ) )
            {
                monitor.Error( $"Candidate package '{c.CSharpName}' has the same full name as '{state.Index[c.Type.FullName!].CSharpName}'." );
                state.Success = false;
            }
            else
            {
                bool root = isRoot( c );
                if( root ) state.Roots.Add( c );
                foreach( var k in mapping.SingleKeys )
                {
                    if( !resourceGroup.IsAssignableFrom( k.Type ) ) continue;
                    if( !state.SingleImplementations.TryGetValue( k, out var list ) )
                    {
                        list = new List<ICachedType>();
                        state.SingleImplementations.Add( k, list );
                    }
                    list.Add( c );
                }
                if( root && state.Result.Add( c ) )
                {
                    state.Queue.Enqueue( c );
                }
            }
        }
        if( !state.Success ) return null;

        while( state.Queue.TryDequeue( out var t ) )
        {
            state.Current = t;
            var visitor = new Follower( state );
            // Don't use &=: the visitor sets state.Success during the read.
            if( !ResPackageRelationReader.Read( monitor, t, ref visitor ) ) state.Success = false;
            foreach( var also in t.AlsoRegisterTypes )
            {
                // A type that is not a resource group is registered for other engines: it is not a package.
                if( CoreCollector.IsResourceGroup( also ) ) state.Follow( monitor, "AlsoRegisterType", new Ref( also ) );
            }
        }
        // A single abstraction that is unique in this closure cannot have more than one kept implementation.
        foreach( var (key, implementations) in state.SingleImplementations )
        {
            if( state.IsUnique( key ) && implementations.Count( state.Result.Contains ) > 1 )
            {
                monitor.Error( $"'{key.CSharpName}' is a single abstraction but more than one kept package implement it: '{implementations.Where( state.Result.Contains ).Select( i => i.CSharpName ).Order().Concatenate( "', '" )}'." );
                state.Success = false;
            }
        }
        return state.Success ? state.Result : null;
    }

    sealed class State
    {
        readonly GlobalTypeCache _typeCache;
        readonly Func<ICachedType, bool>? _isCompatible;
        readonly Func<ICachedType, bool>? _isUnique;
        public readonly Dictionary<object, ICachedType> Index = new();
        public readonly HashSet<ICachedType> Roots = new();
        public readonly Dictionary<ICachedType, List<ICachedType>> SingleImplementations = new();
        public readonly HashSet<ICachedType> Result = new();
        public readonly Queue<ICachedType> Queue = new();
        public ICachedType? Current;
        public bool Success = true;

        public State( GlobalTypeCache typeCache, Func<ICachedType, bool>? isCompatible, Func<ICachedType, bool>? isUnique )
        {
            _typeCache = typeCache;
            _isCompatible = isCompatible;
            _isUnique = isUnique;
        }

        public bool IsCompatible( ICachedType type ) => _isCompatible == null || _isCompatible( type );

        public bool IsUnique( ICachedType abstraction ) => _isUnique == null || _isUnique( abstraction );

        public void Follow( IActivityMonitor monitor, string relName, Ref r )
        {
            Throw.DebugAssert( r.IsValid && !r.IsOptional && Current != null );
            object key = r._ref is Type t ? _typeCache.Get( t ) : r._ref;
            // A reference to an incompatible type concerns another space: it is ignored.
            if( key is ICachedType referenced && !IsCompatible( referenced ) ) return;
            if( !Index.TryGetValue( key, out var target ) )
            {
                if( key is ICachedType abstraction
                    && abstraction.TryGetMapping( monitor, out var mapping )
                    && mapping.IsKey
                    && typeof( IResourceGroup ).IsAssignableFrom( abstraction.Type ) )
                {
                    if( mapping.Cardinality == MappingCardinality.Multiple )
                    {
                        if( relName == "Package" )
                        {
                            monitor.Error( $"The package of '{Current.CSharpName}' cannot be '{abstraction.CSharpName}' that is a multiple abstraction." );
                            Success = false;
                        }
                        // A reference to a multiple abstraction never keeps a package.
                        return;
                    }
                    if( !IsUnique( abstraction ) )
                    {
                        // Several scopes: all the root implementations are kept.
                        SingleImplementations.TryGetValue( abstraction, out var all );
                        var rootImplementations = all?.Where( Roots.Contains ).ToList();
                        if( rootImplementations != null && rootImplementations.Count > 1 )
                        {
                            foreach( var i in rootImplementations )
                            {
                                if( Result.Add( i ) ) Queue.Enqueue( i );
                            }
                            return;
                        }
                    }
                    target = ResolveSingle( monitor, abstraction );
                    if( target == null )
                    {
                        Success = false;
                        return;
                    }
                }
                else
                {
                    monitor.Error( $"'{Current.CSharpName}' references '{r.FullName}' ({relName}) that is not a candidate package." );
                    Success = false;
                    return;
                }
            }
            if( Result.Add( target ) ) Queue.Enqueue( target );
        }

        ICachedType? ResolveSingle( IActivityMonitor monitor, ICachedType key )
        {
            SingleImplementations.TryGetValue( key, out var implementations );
            if( implementations != null )
            {
                var roots = implementations.Where( Roots.Contains ).ToList();
                if( roots.Count == 1 ) return roots[0];
                if( roots.Count == 0 && implementations.Count == 1 ) return implementations[0];
                monitor.Error( $"""
                    Ambiguous single abstraction '{key.CSharpName}' referenced by '{Current!.CSharpName}': it is implemented by '{implementations.Select( i => i.CSharpName ).Order().Concatenate( "', '" )}' and {(roots.Count == 0 ? "none of them is" : $"{roots.Count} of them are")} a root.
                    Exactly one implementation must be a root, or be the only candidate.
                    """ );
            }
            else
            {
                monitor.Error( $"No candidate package implements '{key.CSharpName}' (a single abstraction) referenced by '{Current!.CSharpName}'." );
            }
            return null;
        }
    }

    readonly struct Follower : IResPackageRelationVisitor
    {
        readonly State _state;

        public Follower( State state ) => _state = state;

        public void OnPackage( IActivityMonitor monitor, Ref package ) => _state.Follow( monitor, "Package", package );

        public void OnRelation( IActivityMonitor monitor, ResRelationKind kind, Ref target )
        {
            if( !target.IsOptional ) _state.Follow( monitor, kind.ToString(), target );
        }
    }
}
