using CK.Core;
using Microsoft.Extensions.Configuration;

namespace CK.Setup;

/// <summary>
/// The presence rules of the configured types, from their key in the configuration. They are written once, for the App
/// builder and for the engine (<c>ReadConfiguration</c> of the scopes of the run):
/// <list type="bullet">
///     <item>
///     A configurable type (a feature, an option: <see cref="IConfigurableTypeAttribute"/>) is opt-in or opt-out
///     (<see cref="IsPresent"/>): its key is <c>false</c>, it is disabled; its key is <c>true</c> or a section
///     (<c>"X": {}</c> included), it is enabled; without key, it is enabled when it is opt-out.
///     </item>
///     <item>
///     A singleton (a type that declares its section with <see cref="ConfigurationSectionAttribute"/>) and a
///     configurable real object (<see cref="ConfigurableRealObjectAttribute"/>) have no activation
///     (<see cref="CheckWithoutActivation"/>): a section, <c>true</c> or no key, it applies (with its defaults without a
///     section); <c>false</c> is an error.
///     </item>
/// </list>
/// The rules apply to the types of the set only: a key never brings its type in.
/// </summary>
public static class ConfigurableTypePresence
{
    /// <summary>
    /// Gets whether a configurable type is enabled (see <see cref="ConfigurableTypePresence"/>).
    /// </summary>
    /// <param name="key">The key of the type in its configuration, null when the configuration has no such key.</param>
    /// <param name="optOut">Whether the type is opt-out (<see cref="IConfigurableTypeAttribute.OptOut"/>).</param>
    /// <returns>True when the type is enabled.</returns>
    public static bool IsPresent( IConfigurationSection? key, bool optOut )
    {
        if( key != null && key.Value != null && bool.TryParse( key.Value, out var on ) ) return on;
        return key != null || optOut;
    }

    /// <summary>
    /// Checks the key of a type that has no activation (a singleton, a configurable real object): it always applies, its
    /// key can't be <c>false</c> ("The {kind} '{name}' can't be false.").
    /// </summary>
    /// <param name="monitor">The monitor that receives the error.</param>
    /// <param name="key">The key of the type in its configuration, null when the configuration has no such key.</param>
    /// <param name="kind">The kind of the type, for the error ("singleton", "real object").</param>
    /// <param name="name">The configuration name of the type, for the error.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool CheckWithoutActivation( IActivityMonitor monitor, IConfigurationSection? key, string kind, string name )
    {
        Throw.CheckNotNullArgument( monitor );
        if( key != null && key.Value != null && bool.TryParse( key.Value, out var on ) && !on )
        {
            monitor.Error( $"The {kind} '{name}' can't be false." );
            return false;
        }
        return true;
    }

    /// <summary>
    /// Gets the section of the configuration of an enabled type: its key when it is a section, null for a bare value
    /// (<c>true</c>) or without key (the type has its defaults).
    /// </summary>
    /// <typeparam name="T">The type of the section.</typeparam>
    /// <param name="key">The key of the type in its configuration, null when the configuration has no such key.</param>
    /// <returns>The section of the type or null.</returns>
    public static T? GetSection<T>( T? key ) where T : class, IConfigurationSection => key != null && key.Value == null ? key : null;
}
