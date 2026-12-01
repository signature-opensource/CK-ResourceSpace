using CK.Core;
using Microsoft.Extensions.Configuration;

namespace CK.Setup;

/// <summary>
/// The presence rule of a configurable type (an aspect, a singleton...): whether it is enabled, from its key in the
/// configuration and its <see cref="TypeActivation"/>. It is written once, for the App builder (the aspects) and for the
/// engine (<c>ReadConfiguration</c> of the scopes of the run):
/// <list type="bullet">
///     <item>its key is <c>false</c>: it is disabled, an error when it is <see cref="TypeActivation.Required"/>;</item>
///     <item>its key is <c>true</c> or a section (<c>"X": {}</c> included): it is enabled;</item>
///     <item>without key: it is enabled unless it is <see cref="TypeActivation.Optional"/>.</item>
/// </list>
/// The rule applies to the types of the set only: a key never brings its type in. A singleton (a type that declares its
/// section with <see cref="ConfigurationSectionAttribute"/>) and a configurable real object
/// (<see cref="ConfigurableRealObjectAttribute"/>) have no activation: they are always enabled, as a
/// <see cref="TypeActivation.Required"/> type (their key can't be <c>false</c>).
/// </summary>
public static class ConfigurableTypePresence
{
    /// <summary>
    /// Gets whether a configurable type is enabled (see <see cref="ConfigurableTypePresence"/>). A <c>false</c> key of a
    /// <see cref="TypeActivation.Required"/> type is disabled here: <see cref="TryGetPresence"/> reports it.
    /// </summary>
    /// <param name="key">The key of the type in its configuration, null when the configuration has no such key.</param>
    /// <param name="activation">The activation of the type.</param>
    /// <returns>True when the type is enabled.</returns>
    public static bool IsPresent( IConfigurationSection? key, TypeActivation activation )
    {
        if( key != null && key.Value != null && bool.TryParse( key.Value, out var on ) ) return on;
        return key != null || activation != TypeActivation.Optional;
    }

    /// <summary>
    /// Gets whether a configurable type is enabled (see <see cref="ConfigurableTypePresence"/>), or the error of a
    /// <c>false</c> key for a <see cref="TypeActivation.Required"/> type: "The {kind} '{name}' is required: it can't be false.".
    /// </summary>
    /// <param name="monitor">The monitor that receives the error.</param>
    /// <param name="key">The key of the type in its configuration, null when the configuration has no such key.</param>
    /// <param name="activation">The activation of the type.</param>
    /// <param name="kind">The kind of the type, for the error ("AppContext aspect", "singleton"...).</param>
    /// <param name="name">The configuration name of the type, for the error.</param>
    /// <param name="isPresent">Whether the type is enabled.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool TryGetPresence( IActivityMonitor monitor,
                                       IConfigurationSection? key,
                                       TypeActivation activation,
                                       string kind,
                                       string name,
                                       out bool isPresent )
    {
        Throw.CheckNotNullArgument( monitor );
        isPresent = IsPresent( key, activation );
        if( !isPresent && key != null && activation == TypeActivation.Required )
        {
            monitor.Error( $"The {kind} '{name}' is required: it can't be false." );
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
