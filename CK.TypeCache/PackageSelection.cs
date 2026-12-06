using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.TypeCache;

/// <summary>
/// Computes the packages of an App (a BinPath): see <see cref="PackageSelection{T}"/>.
/// </summary>
public static class PackageSelection
{
    /// <summary>
    /// Computes the packages of a BinPath from its head assemblies.
    /// </summary>
    /// <param name="heads">The head assemblies of the BinPath (<see cref="AssemblyCache.BinPathGroup.HeadAssemblies"/>).</param>
    /// <param name="packages">The written packages (the names of their assemblies): the roots. Empty for the playground.</param>
    /// <param name="excludedPackages">The excluded packages (the names of their assemblies).</param>
    /// <returns>The selection.</returns>
    public static PackageSelection<CachedAssembly> Compute( IEnumerable<CachedAssembly> heads,
                                                           IReadOnlyCollection<string> packages,
                                                           IReadOnlyCollection<string> excludedPackages )
    {
        Throw.CheckNotNullArgument( heads );
        return PackageSelection<CachedAssembly>.Compute( heads.Where( h => h.Kind.IsModel() ),
                                                         a => a.Name,
                                                         a => a.Models,
                                                         a => a.RawReferencedAssemblies,
                                                         packages,
                                                         excludedPackages );
    }
}

/// <summary>
/// The packages of an App (a BinPath): the Model assemblies whose types are in its set. A package is the set of the types
/// of its assembly as the type cache computes them; its closure is the Models that it references (<see cref="CachedAssembly.Models"/>,
/// the <c>[RemoveModel]</c> applied).
/// <list type="bullet">
///   <item>
///   The roots are the written packages (<c>"*, Assembly"</c> in the types); with none, the head assemblies of the BinPath
///   (the playground: every Model is in).
///   </item>
///   <item>
///   The kept packages are the ones that a root reaches without crossing an excluded package: an excluded package cuts the
///   closure, its types leave with the packages that only it brings (a package that a kept one also brings stays).
///   </item>
///   <item>
///   With written roots, a Model of the BinPath that no root reaches is out of the set (the references of the App bring
///   it but no package selects it): a warning.
///   </item>
/// </list>
/// The engine (<c>BinPathTypeGroup</c> of CK.TypeSet) and the configurator (its worker) compute the packages of an App with this. The type
/// parameter is the package (a <see cref="CachedAssembly"/> for the engine).
/// </summary>
/// <typeparam name="T">The type of a package.</typeparam>
public sealed class PackageSelection<T> where T : class
{
    readonly Func<T, string> _name;
    readonly IReadOnlySet<T> _models;
    readonly IReadOnlySet<T> _kept;
    readonly IReadOnlySet<T> _cut;
    readonly IReadOnlyList<T> _unreached;
    readonly IReadOnlyList<string> _unknownPackages;
    readonly IReadOnlyList<string> _unmatchedExclusions;
    readonly IReadOnlyList<T> _excludedRoots;

    PackageSelection( Func<T, string> name,
                      IReadOnlySet<T> models,
                      IReadOnlySet<T> kept,
                      IReadOnlySet<T> cut,
                      IReadOnlyList<T> unreached,
                      IReadOnlyList<string> unknownPackages,
                      IReadOnlyList<string> unmatchedExclusions,
                      IReadOnlyList<T> excludedRoots )
    {
        _name = name;
        _models = models;
        _kept = kept;
        _cut = cut;
        _unreached = unreached;
        _unknownPackages = unknownPackages;
        _unmatchedExclusions = unmatchedExclusions;
        _excludedRoots = excludedRoots;
    }

    /// <summary>
    /// Gets all the packages of the BinPath: the heads and their closures.
    /// </summary>
    public IReadOnlySet<T> Models => _models;

    /// <summary>
    /// Gets the packages whose types are in the set.
    /// </summary>
    public IReadOnlySet<T> Kept => _kept;

    /// <summary>
    /// Gets the packages that the exclusions remove: the excluded ones and the ones that only they bring.
    /// </summary>
    public IReadOnlySet<T> Cut => _cut;

    /// <summary>
    /// Gets the packages of the BinPath that no written root reaches (the "top" ones: the closure of another unreached
    /// one is not listed), ordered by name. Always empty without written roots.
    /// </summary>
    public IReadOnlyList<T> Unreached => _unreached;

    /// <summary>
    /// Gets the written packages that are not packages of the BinPath (the App doesn't reference them): errors.
    /// </summary>
    public IReadOnlyList<string> UnknownPackages => _unknownPackages;

    /// <summary>
    /// Gets the excluded packages that are not in the closure of the roots: they match nothing.
    /// </summary>
    public IReadOnlyList<string> UnmatchedExclusions => _unmatchedExclusions;

    /// <summary>
    /// Gets the excluded packages that are roots, ordered by name: a head of the BinPath (nothing else in it brings it) or
    /// a written package. Excluding it is removing its reference while the reference stays: a warning.
    /// </summary>
    public IReadOnlyList<T> ExcludedRoots => _excludedRoots;

    /// <summary>
    /// Gets whether the types of an assembly are in the set as far as the packages are concerned: it is kept, or it is
    /// not a package of the BinPath (a type that a package adds with <c>[AddType]</c> from another assembly).
    /// </summary>
    /// <param name="assembly">The assembly of a type.</param>
    /// <returns>True when the packages keep its types.</returns>
    public bool Keeps( T assembly ) => !_models.Contains( assembly ) || _kept.Contains( assembly );

    /// <summary>
    /// Computes the packages of a BinPath.
    /// </summary>
    /// <param name="heads">The head packages of the BinPath.</param>
    /// <param name="name">The name of a package.</param>
    /// <param name="closure">The closure of a package (its curated Models): a root reaches nothing outside its own.</param>
    /// <param name="references">The direct references of a package (the ones that are not in its closure are ignored).</param>
    /// <param name="packages">The written packages (their names): the roots. Empty for the playground.</param>
    /// <param name="excludedPackages">The excluded packages (their names).</param>
    /// <returns>The selection.</returns>
    public static PackageSelection<T> Compute( IEnumerable<T> heads,
                                               Func<T, string> name,
                                               Func<T, IReadOnlySet<T>> closure,
                                               Func<T, IEnumerable<T>> references,
                                               IReadOnlyCollection<string> packages,
                                               IReadOnlyCollection<string> excludedPackages )
    {
        Throw.CheckNotNullArgument( heads );
        Throw.CheckNotNullArgument( name );
        Throw.CheckNotNullArgument( closure );
        Throw.CheckNotNullArgument( references );
        Throw.CheckNotNullArgument( packages );
        Throw.CheckNotNullArgument( excludedPackages );
        var headList = heads.ToList();
        var models = new HashSet<T>();
        foreach( var h in headList )
        {
            models.Add( h );
            models.UnionWith( closure( h ) );
        }
        var byName = models.ToDictionary( name, StringComparer.OrdinalIgnoreCase );

        var unknown = new List<string>();
        List<T> roots;
        if( packages.Count > 0 )
        {
            roots = new List<T>();
            foreach( var p in packages.Order( StringComparer.OrdinalIgnoreCase ) )
            {
                if( byName.TryGetValue( p, out var a ) ) roots.Add( a );
                else unknown.Add( p );
            }
        }
        else
        {
            roots = headList;
        }
        var excluded = new HashSet<T>();
        foreach( var p in excludedPackages )
        {
            if( byName.TryGetValue( p, out var a ) ) excluded.Add( a );
        }

        var all = Reach( roots, null );
        var kept = Reach( roots, excluded );
        var cut = new HashSet<T>( all.Where( a => !kept.Contains( a ) ) );
        var unmatched = excludedPackages.Where( p => !byName.TryGetValue( p, out var a ) || !all.Contains( a ) )
                                        .Order( StringComparer.OrdinalIgnoreCase )
                                        .ToList();
        var unreached = new List<T>();
        if( packages.Count > 0 )
        {
            var outside = models.Where( m => !all.Contains( m ) ).ToList();
            unreached.AddRange( outside.Where( m => !outside.Any( o => o != m && closure( o ).Contains( m ) ) )
                                       .OrderBy( name, StringComparer.OrdinalIgnoreCase ) );
        }
        var excludedRoots = roots.Where( excluded.Contains ).Distinct().OrderBy( name, StringComparer.OrdinalIgnoreCase ).ToList();
        return new PackageSelection<T>( name, models, kept, cut, unreached, unknown, unmatched, excludedRoots );

        // The packages that the roots reach, never entering an excluded one. A root reaches only its own closure: a
        // [RemoveModel] of a root removes an indirect reference.
        HashSet<T> Reach( List<T> roots, HashSet<T>? excluded )
        {
            var result = new HashSet<T>();
            var stack = new Stack<T>();
            foreach( var r in roots )
            {
                if( excluded != null && excluded.Contains( r ) ) continue;
                var rootClosure = closure( r );
                var visited = new HashSet<T> { r };
                result.Add( r );
                stack.Push( r );
                while( stack.TryPop( out var a ) )
                {
                    var aClosure = closure( a );
                    foreach( var d in references( a ) )
                    {
                        if( !aClosure.Contains( d ) || !rootClosure.Contains( d ) ) continue;
                        if( excluded != null && excluded.Contains( d ) ) continue;
                        if( visited.Add( d ) )
                        {
                            result.Add( d );
                            stack.Push( d );
                        }
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Logs the problems of this selection: an error for an unknown package, a warning for an exclusion that matches
    /// nothing, for an excluded root and for the packages that no root reaches.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="binPathName">The name of the BinPath.</param>
    /// <returns>False when an error has been logged.</returns>
    public bool LogProblems( IActivityMonitor monitor, string binPathName )
    {
        foreach( var p in _unknownPackages )
        {
            monitor.Error( $"BinPath '{binPathName}' selects the package '*, {p}' but it is not a Model of the BinPath: add its PackageReference to the App project." );
        }
        foreach( var p in _unmatchedExclusions )
        {
            monitor.Warn( $"BinPath '{binPathName}' excludes the package '*, {p}' but no package of the BinPath brings it: the exclusion matches nothing, remove it." );
        }
        foreach( var r in _excludedRoots )
        {
            monitor.Warn( $"BinPath '{binPathName}' excludes the package '*, {_name( r )}' that is one of its roots (nothing else in it brings it): remove its reference (the PackageReference of the App project) rather than excluding it." );
        }
        if( _unreached.Count > 0 )
        {
            monitor.Warn( $"BinPath '{binPathName}' references {_unreached.Count} package(s) that no package of its Types brings: '{_unreached.Select( _name ).Concatenate( "', '" )}'. They are not in its set: remove their PackageReference or add them to the Types." );
        }
        return _unknownPackages.Count == 0;
    }
}
