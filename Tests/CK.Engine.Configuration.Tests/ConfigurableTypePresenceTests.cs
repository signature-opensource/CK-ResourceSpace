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

    [TestCase( """{}""", TypeActivation.Optional, false )]
    [TestCase( """{}""", TypeActivation.ByDefault, true )]
    [TestCase( """{}""", TypeActivation.Required, true )]
    [TestCase( """{ "X": true }""", TypeActivation.Optional, true )]
    [TestCase( """{ "X": true }""", TypeActivation.ByDefault, true )]
    [TestCase( """{ "X": {} }""", TypeActivation.Optional, true )]
    [TestCase( """{ "X": { "A": 1 } }""", TypeActivation.Optional, true )]
    [TestCase( """{ "X": false }""", TypeActivation.Optional, false )]
    [TestCase( """{ "X": false }""", TypeActivation.ByDefault, false )]
    [TestCase( """{ "X": "False" }""", TypeActivation.ByDefault, false )]
    // A value that is not a boolean is a key: the type is present (without section).
    [TestCase( """{ "X": "something" }""", TypeActivation.Optional, true )]
    public void the_key_and_the_activation_decide( string json, TypeActivation activation, bool expected )
    {
        var key = Key( json );
        ConfigurableTypePresence.IsPresent( key, activation ).ShouldBe( expected );
        ConfigurableTypePresence.TryGetPresence( TestHelper.Monitor, key, activation, "aspect", "X", out var isPresent ).ShouldBeTrue();
        isPresent.ShouldBe( expected );
    }

    [Test]
    public void a_Required_type_cannot_be_false()
    {
        var key = Key( """{ "X": false }""" );
        ConfigurableTypePresence.IsPresent( key, TypeActivation.Required ).ShouldBeFalse();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            ConfigurableTypePresence.TryGetPresence( TestHelper.Monitor, key, TypeActivation.Required, "AppContext aspect", "X", out var isPresent ).ShouldBeFalse();
            isPresent.ShouldBeFalse();
            texts.ShouldContain( "The AppContext aspect 'X' is required: it can't be false." );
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
