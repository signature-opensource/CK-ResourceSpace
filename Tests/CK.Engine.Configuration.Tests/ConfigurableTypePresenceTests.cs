using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppBuilder.Tests;

[TestFixture]
public class ConfigurableTypePresenceTests
{
    // The key "X" of the configuration, null when the JSON has none.
    static ImmutableConfigurationSection? Key( string json ) => ImmutableConfigurationSection.CreateFromJson( "Singletons", json ).TryGetSection( "X" );

    [TestCase( """{}""", false, false )]
    [TestCase( """{}""", true, true )]
    [TestCase( """{ "X": true }""", false, true )]
    [TestCase( """{ "X": true }""", true, true )]
    [TestCase( """{ "X": {} }""", false, true )]
    [TestCase( """{ "X": { "A": 1 } }""", false, true )]
    [TestCase( """{ "X": false }""", false, false )]
    [TestCase( """{ "X": false }""", true, false )]
    [TestCase( """{ "X": "False" }""", true, false )]
    // A value that is not a boolean is a key: the type is present (without section).
    [TestCase( """{ "X": "something" }""", false, true )]
    public void the_key_and_opt_in_or_opt_out_decide( string json, bool optOut, bool expected )
    {
        ConfigurableTypePresence.IsPresent( Key( json ), optOut ).ShouldBe( expected );
    }

    [TestCase( """{}""" )]
    [TestCase( """{ "X": true }""" )]
    [TestCase( """{ "X": {} }""" )]
    [TestCase( """{ "X": { "A": 1 } }""" )]
    public void a_type_without_activation_always_applies( string json )
    {
        ConfigurableTypePresence.CheckWithoutActivation( TestHelper.Monitor, Key( json ), "real object", "X" ).ShouldBeTrue();
    }

    [TestCase( """{ "X": false }""" )]
    [TestCase( """{ "X": "False" }""" )]
    public void a_type_without_activation_cannot_be_false( string json )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            ConfigurableTypePresence.CheckWithoutActivation( TestHelper.Monitor, Key( json ), "real object", "X" ).ShouldBeFalse();
            texts.ShouldContain( "The real object 'X' can't be false." );
        }
    }

    [Test]
    public void the_section_of_a_type_is_its_key_when_it_is_an_object()
    {
        ConfigurableTypePresence.GetSection( Key( """{ "X": { "A": 1 } }""" ) ).ShouldNotBeNull()["A"].ShouldBe( "1" );
        ConfigurableTypePresence.GetSection( Key( """{ "X": true }""" ) ).ShouldBeNull();
        ConfigurableTypePresence.GetSection( Key( """{}""" ) ).ShouldBeNull();
    }
}
