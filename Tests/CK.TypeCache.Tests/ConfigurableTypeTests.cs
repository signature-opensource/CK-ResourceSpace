using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using static CK.Testing.MonitorTestHelper;

namespace CK.TypeCache.Tests;

[TestFixture]
public class ConfigurableTypeTests
{
    [AttributeUsage( AttributeTargets.Class, AllowMultiple = true, Inherited = true )]
    sealed class ConfigurableAttribute : Attribute, IConfigurablePackageAttribute
    {
        public ConfigurableAttribute( string name )
        {
            Name = name;
        }

        public string Name { get; }

        public bool OptOut { get; init; }
    }

    [AttributeUsage( AttributeTargets.Class, AllowMultiple = true, Inherited = false )]
    sealed class OptionalAttribute : Attribute, IOptionalResourceGroupAttribute
    {
        public OptionalAttribute( bool isOptional ) => IsOptional = isOptional;

        public bool IsOptional { get; }
    }

    [Configurable( "Http.Endpoint" )]
    public class OptionalFeature : IResourceGroup { }

    [Configurable( "Mail", OptOut = true )]
    public class DefaultFeature : IResourceGroup { }

    // The name is not inherited: a specialization is not a configurable type (but it inherits the optionality).
    public class SpecializedFeature : OptionalFeature { }

    public class PlainPackage : IResourceGroup { }

    [Optional( true )]
    public abstract class OptionalBase : IResourceGroup { }

    public class OptionalByBase : OptionalBase { }

    [Optional( false )]
    public class NotOptionalAnymore : OptionalBase { }

    [Optional( true ), Optional( false )]
    public class Disagreement : IResourceGroup { }

    [Configurable( "Abstract" )]
    public abstract class AbstractConfigurable : IResourceGroup { }

    [Configurable( "NoPackage" )]
    public class NotAPackage { }

    [Configurable( "2Bad" )]
    public class BadName : IResourceGroup { }

    [Configurable( "One" ), Configurable( "Two" )]
    public class TwoNames : IResourceGroup { }

    // The two kinds without an activation: they are not packages.
    [ConfigurableRealObject( "Db" )]
    public class DbServer : IConfigurableRealObject { }

    [ConfigurableSingleton( "Runner" )]
    public class RunnerSettings : IConfigurableSingletonAutoService { }

    static IConfigurableTypeAttribute? Get( GlobalTypeCache cache, Type t )
    {
        cache.Get( t ).TryGetConfigurableType( TestHelper.Monitor, out var c ).ShouldBeTrue();
        return c;
    }

    [Test]
    public void a_configurable_package_has_a_name_and_is_opt_in_or_opt_out()
    {
        var cache = new GlobalTypeCache();
        var o = Get( cache, typeof( OptionalFeature ) ).ShouldBeAssignableTo<IConfigurablePackageAttribute>().ShouldNotBeNull();
        o.Name.ShouldBe( "Http.Endpoint" );
        o.OptOut.ShouldBeFalse();
        Get( cache, typeof( DefaultFeature ) ).ShouldBeAssignableTo<IConfigurablePackageAttribute>().ShouldNotBeNull().OptOut.ShouldBeTrue();
        Get( cache, typeof( PlainPackage ) ).ShouldBeNull();
        Get( cache, typeof( SpecializedFeature ) ).ShouldBeNull();
    }

    [Test]
    public void a_configurable_real_object_and_a_configurable_singleton_are_configurable_types_without_activation()
    {
        var cache = new GlobalTypeCache();
        var db = Get( cache, typeof( DbServer ) ).ShouldNotBeNull();
        db.Name.ShouldBe( "Db" );
        db.ShouldNotBeAssignableTo<IConfigurablePackageAttribute>();
        cache.Get( typeof( DbServer ) ).IsOptional.ShouldBeFalse();
        var runner = Get( cache, typeof( RunnerSettings ) ).ShouldNotBeNull();
        runner.Name.ShouldBe( "Runner" );
        runner.ShouldNotBeAssignableTo<IConfigurablePackageAttribute>();
        cache.Get( typeof( RunnerSettings ) ).IsOptional.ShouldBeFalse();
    }

    [Test]
    public void an_opt_in_configurable_package_is_optional()
    {
        var cache = new GlobalTypeCache();
        cache.Get( typeof( OptionalFeature ) ).IsOptional.ShouldBeTrue();
        cache.Get( typeof( DefaultFeature ) ).IsOptional.ShouldBeFalse();
        cache.Get( typeof( SpecializedFeature ) ).IsOptional.ShouldBeTrue();
    }

    [Test]
    public void the_optionality_is_the_closest_declaration_in_the_base_classes()
    {
        var cache = new GlobalTypeCache();
        cache.Get( typeof( PlainPackage ) ).IsOptional.ShouldBeFalse();
        cache.Get( typeof( OptionalByBase ) ).IsOptional.ShouldBeTrue();
        cache.Get( typeof( NotOptionalAnymore ) ).IsOptional.ShouldBeFalse();
        cache.Get( typeof( Disagreement ) ).IsOptional.ShouldBeFalse();
    }

    [TestCase( typeof( AbstractConfigurable ), "it is not a package (a concrete IResourceGroup)" )]
    [TestCase( typeof( NotAPackage ), "it is not a package (a concrete IResourceGroup)" )]
    [TestCase( typeof( BadName ), "The configuration name '2Bad'" )]
    [TestCase( typeof( TwoNames ), "has 2 configurable type attributes" )]
    public void an_invalid_declaration_is_an_error_logged_once( Type t, string expected )
    {
        var cache = new GlobalTypeCache();
        var type = cache.Get( t );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            type.TryGetConfigurableType( TestHelper.Monitor, out var c ).ShouldBeFalse();
            c.ShouldBeNull();
            texts.ShouldContain( m => m.Contains( expected ) );
        }
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            type.TryGetConfigurableType( TestHelper.Monitor, out _ ).ShouldBeFalse();
            texts.ShouldBeEmpty();
        }
    }

    [TestCase( "HttpEndpoint", true )]
    [TestCase( "Cris.Sender2", true )]
    [TestCase( "2Cris", false )]
    [TestCase( "Cris.", false )]
    [TestCase( "Cris..Sender", false )]
    [TestCase( "Cris-Sender", false )]
    [TestCase( "Full.Name, Assembly", false )]
    [TestCase( "", false )]
    [TestCase( null, false )]
    public void configuration_names_are_identifiers( string? name, bool valid )
    {
        ICachedType.IsValidConfigurationName( name ).ShouldBe( valid );
    }
}
