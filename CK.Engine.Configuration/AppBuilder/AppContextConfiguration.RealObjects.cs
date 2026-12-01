using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace CK.Setup;

public sealed partial class AppContextConfiguration
{
    /// <summary>
    /// Gets the entries of the <c>"$LOCK"</c> of the configurable real objects (at the root of the AppContext, or in their
    /// sections): <see cref="ProjectRealObjects"/> projects them in the Apps with the sections they lock.
    /// </summary>
    public IReadOnlyList<ConfigurationLockEntry> RealObjectLocks => _realObjectLocks;

    /// <summary>
    /// Gets the root keys of the AppContext that are not structural (see <see cref="StructuralKeys"/>): each one is the
    /// section of a configurable real object (see <see cref="ConfigurableRealObjectAttribute"/>).
    /// <see cref="ProjectRealObjects"/> checks that an App of the AppContext holds it.
    /// </summary>
    public IEnumerable<string> RealObjectKeys => _realObjectsNode.Select( kv => kv.Key );

    /// <summary>
    /// Projects the sections of the configurable real objects (the root keys of the AppContext that are not structural,
    /// see <see cref="RealObjectKeys"/>) in the Apps whose type set holds them: each App receives the root key <c>"X"</c>
    /// with the keys of its own most specialized type only (an App without the real object receives nothing), and the
    /// <c>"$LOCK"</c> of these sections (<see cref="RealObjectLocks"/>). Once projected, a section of a real object is a
    /// root key of the App (<see cref="AppConfiguration.Configuration"/>): its locks, its Compile values and its secrets
    /// are handled like any other value of the App, and it is written in the host's "appsettings.json" at the same path.
    /// <para>
    /// Called by the builder once the type sets of the Apps are known, before the contributors run. A root key of the
    /// AppContext that is not a real object of one of its Apps is an error (nothing at this root is read by a host),
    /// and so are a lock on a real object that no App holds and a key of an App named like a real object that it holds.
    /// The names of the real objects of an App are declared as its <see cref="AppConfiguration.ConfigurableTypeKeys"/>.
    /// </para>
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="realObjects">
    /// The configurable real objects of an App: their name and the keys of the most specialized type of the App (null or
    /// empty when the App holds none).
    /// </param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public bool ProjectRealObjects( IActivityMonitor monitor, Func<AppConfiguration, IReadOnlyDictionary<string, IReadOnlyCollection<string>>?> realObjects )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( realObjects );
        var rootPath = _configuration.Path;
        var usedLocks = new HashSet<ConfigurationLockEntry>();
        var held = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        bool success = true;
        for( int i = 0; i < _apps.Count; ++i )
        {
            var a = _apps[i];
            var declared = realObjects( a );
            if( declared == null || declared.Count == 0 ) continue;
            var objects = new Dictionary<string, IReadOnlyCollection<string>>( declared, StringComparer.OrdinalIgnoreCase );
            held.UnionWith( objects.Keys );
            var node = (JsonObject)_appNodes[i];
            bool changed = false;
            foreach( var (name, keys) in objects )
            {
                a.DeclareConfigurableTypeKey( name );
                var own = node.Select( kv => kv.Key ).FirstOrDefault( k => k.Equals( name, StringComparison.OrdinalIgnoreCase ) );
                if( own != null )
                {
                    monitor.Error( $"\"{a.Configuration.Path}:{own}\": '{name}' is a configurable real object, it is configured by the AppContext (its root key \"{name}\"), for all its Apps." );
                    success = false;
                    continue;
                }
                var source = _realObjectsNode.FirstOrDefault( kv => kv.Key.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Value;
                if( source is not JsonObject o ) continue;
                var section = new JsonObject( new JsonNodeOptions { PropertyNameCaseInsensitive = true } );
                foreach( var (key, value) in o )
                {
                    if( keys.Contains( key, StringComparer.OrdinalIgnoreCase ) ) section[key] = value?.DeepClone();
                }
                if( section.Count > 0 )
                {
                    node[name] = section;
                    changed = true;
                }
            }
            if( changed ) a.Configuration = ImmutableConfigurationSection.CreateFromJson( a.Configuration.Path, node.ToJsonString() );
            // The locks of the sections that the App receives, relative to its own root.
            foreach( var l in _realObjectLocks )
            {
                var relativeObject = l.ObjectPath.Length > rootPath.Length ? l.ObjectPath[(rootPath.Length + 1)..] : "";
                var target = relativeObject.Length > 0 ? $"{relativeObject}:{l.Pattern}" : l.Pattern;
                var segments = target.Split( ':' );
                if( !objects.ContainsKey( segments[0] ) ) continue;
                // A literal key of a more specialized type than the App's is not a value of the App.
                if( segments.Length > 1
                    && segments[1] != "*"
                    && !objects[segments[0]].Contains( segments[1], StringComparer.OrdinalIgnoreCase ) )
                {
                    continue;
                }
                a.AddLock( new ConfigurationLockEntry( relativeObject.Length > 0
                                                            ? $"{a.Configuration.Path}:{relativeObject}"
                                                            : a.Configuration.Path,
                                                       l.Pattern,
                                                       l.Level ) );
                usedLocks.Add( l );
            }
        }
        // Nothing at the root of an AppContext is read by a host: a key that is not a real object of an App is an error.
        foreach( var (key, _) in _realObjectsNode )
        {
            if( held.Contains( key ) ) continue;
            monitor.Error( $"Unknown key '{key}' at the root of the AppContext (\"{rootPath}\"): no App holds a configurable real object named '{key}' (the root has its \"App\" or its \"Apps\", and the sections of its configurable real objects)." );
            success = false;
        }
        foreach( var l in _realObjectLocks.Where( l => !usedLocks.Contains( l ) ) )
        {
            monitor.Error( $"{l} locks a configurable real object that no App of the AppContext holds." );
            success = false;
        }
        return success;
    }
}
