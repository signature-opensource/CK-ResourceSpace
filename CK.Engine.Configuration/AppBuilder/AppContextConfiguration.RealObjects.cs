using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace CK.Setup;

public sealed partial class AppContextConfiguration
{
    /// <summary>
    /// Gets the entries of the <c>"$LOCK"</c> of the configurable real objects (in the <c>"RealObjects"</c> at the root):
    /// <see cref="ProjectRealObjects"/> projects them in the Apps with the sections they lock.
    /// </summary>
    public IReadOnlyList<ConfigurationLockEntry> RealObjectLocks => _realObjectLocks;

    /// <summary>
    /// Projects the sections of the configurable real objects (the <c>"RealObjects"</c> at the root of the AppContext, see
    /// <see cref="RealObjectsKey"/>) in the Apps whose type set holds them: each App receives <c>"RealObjects:X"</c> with
    /// the keys of its own most specialized type only (an App without the real object receives nothing), and the
    /// <c>"$LOCK"</c> of these sections (<see cref="RealObjectLocks"/>). Once projected, a section of a real object is a
    /// path of the App (<see cref="AppConfiguration.Configuration"/>): its locks, its Compile values and its secrets are
    /// handled like any other value of the App, and it is written in the host's "appsettings.json" at the same path.
    /// <para>
    /// Called by the builder once the type sets of the Apps are known, before the contributors run. A lock on a real
    /// object that no App holds is an error.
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
        var rootPath = $"{_configuration.Path}:{RealObjectsKey}";
        var usedLocks = new HashSet<ConfigurationLockEntry>();
        for( int i = 0; i < _apps.Count; ++i )
        {
            var a = _apps[i];
            var declared = realObjects( a );
            if( declared == null || declared.Count == 0 ) continue;
            var objects = new Dictionary<string, IReadOnlyCollection<string>>( declared, StringComparer.OrdinalIgnoreCase );
            var projected = new JsonObject();
            foreach( var (name, keys) in objects )
            {
                var source = _realObjectsNode?.FirstOrDefault( kv => kv.Key.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Value;
                if( source is not JsonObject o ) continue;
                var section = new JsonObject();
                foreach( var (key, value) in o )
                {
                    if( keys.Contains( key, StringComparer.OrdinalIgnoreCase ) ) section[key] = value?.DeepClone();
                }
                if( section.Count > 0 ) projected[name] = section;
            }
            var node = (JsonObject)_appNodes[i];
            if( projected.Count > 0 )
            {
                node[RealObjectsKey] = projected;
                a.Configuration = ImmutableConfigurationSection.CreateFromJson( a.Configuration.Path, node.ToJsonString() );
            }
            // The locks of the sections that the App receives, relative to its own "RealObjects".
            foreach( var l in _realObjectLocks )
            {
                var relativeObject = l.ObjectPath.Length > rootPath.Length ? l.ObjectPath[(rootPath.Length + 1)..] : "";
                var target = relativeObject.Length > 0 ? $"{relativeObject}:{l.Pattern}" : l.Pattern;
                var segments = target.Split( ':' );
                if( segments[0] != "*" && !objects.ContainsKey( segments[0] ) ) continue;
                // A literal key of a more specialized type than the App's is not a value of the App.
                if( segments[0] != "*"
                    && segments.Length > 1
                    && segments[1] != "*"
                    && !objects[segments[0]].Contains( segments[1], StringComparer.OrdinalIgnoreCase ) )
                {
                    continue;
                }
                a.AddLock( new ConfigurationLockEntry( relativeObject.Length > 0
                                                            ? $"{a.Configuration.Path}:{RealObjectsKey}:{relativeObject}"
                                                            : $"{a.Configuration.Path}:{RealObjectsKey}",
                                                       l.Pattern,
                                                       l.Level ) );
                usedLocks.Add( l );
            }
        }
        bool success = true;
        foreach( var l in _realObjectLocks.Where( l => !usedLocks.Contains( l ) ) )
        {
            monitor.Error( $"{l} locks a configurable real object that no App of the AppContext holds." );
            success = false;
        }
        return success;
    }
}
