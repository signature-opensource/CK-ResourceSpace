using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppBuilder.Tests;

[TestFixture]
public class ConfigurableTypesTests
{
    [ConfigurableRealObject( "Db" )]
    public class DbServer : IConfigurableRealObject
    {
        public string? ConnectionString { get; init; }
    }

    public class PooledDbServer : DbServer
    {
        public int Pool { get; init; } = 10;
    }

    public class OtherDbServer : DbServer
    {
    }

    [ConfigurableRealObject( "Again" )]
    public class RedeclaringDbServer : DbServer
    {
    }

    [ConfigurableRealObject( "Abstract" )]
    public abstract class AbstractServer : IConfigurableRealObject
    {
    }

    [ConfigurableRealObject( "NotAModel" )]
    public class NotAModelServer : IRealObject
    {
    }

    [ConfigurableRealObject( "NotARealObject" )]
    public class NotARealObjectServer : IConfigurationModel
    {
    }

    public class UnnamedServer : IConfigurableRealObject
    {
    }

    [ConfigurableRealObject( "Apps" )]
    public class StructuralServer : IConfigurableRealObject
    {
    }

    [ConfigurableSingleton( "Runner" )]
    public class RunnerSettings : IConfigurableSingletonAutoService
    {
        [Run]
        public int RunnerCount { get; set; } = 1;
    }

    public class FastRunnerSettings : RunnerSettings
    {
        public bool Fast { get; init; }
    }

    public class SlowRunnerSettings : RunnerSettings
    {
    }

    [ConfigurableSingleton( "Fast" )]
    public class RedeclaringRunnerSettings : RunnerSettings
    {
    }

    [ConfigurableSingleton( "NotAService" )]
    public class NotAServiceSettings : IConfigurationModel
    {
    }

    public class UnnamedSettings : IConfigurableSingletonAutoService
    {
    }

    // The same name as the real object (case insensitive).
    [ConfigurableSingleton( "db" )]
    public class DbSettings : IConfigurableSingletonAutoService
    {
    }

    [ConfigurableSingleton( "Types" )]
    public class AppKeySettings : IConfigurableSingletonAutoService
    {
    }

    [ConfigurableSingleton( "InstanceCount" )]
    public class FleetKeySettings : IConfigurableSingletonAutoService
    {
    }

    [ConfigurableSingleton( "Secrets" )]
    public class HostKeySettings : IConfigurableSingletonAutoService
    {
    }

    [ConfigurableSingleton( "Bad-Name" )]
    public class BadNameSettings : IConfigurableSingletonAutoService
    {
    }

    [ConfigurableSingleton( "NoDefaultConstructor" )]
    public class NoDefaultConstructorSettings : IConfigurableSingletonAutoService
    {
        public NoDefaultConstructorSettings( int value )
        {
        }
    }

    [ConfigurableRealObject( "Both" ), ConfigurableSingleton( "Both" )]
    public class BothKinds : IConfigurableRealObject, IConfigurableSingletonAutoService
    {
    }

    static IReadOnlyList<ConfigurableType>? Collect( params Type[] types )
        => ConfigurableTypes.TryCollect( TestHelper.Monitor, types, out var r ) ? r : null;

    static void CollectFails( string expected, params Type[] types )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            ConfigurableTypes.TryCollect( TestHelper.Monitor, types, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void a_configurable_real_object_is_named_by_its_attribute()
    {
        var r = Collect( typeof( DbServer ), typeof( string ) ).ShouldNotBeNull().ShouldHaveSingleItem();
        r.Kind.ShouldBe( ConfigurableTypeKind.RealObject );
        r.Name.ShouldBe( "Db" );
        r.DecoratedType.ShouldBe( typeof( DbServer ) );
        r.Type.ShouldBe( typeof( DbServer ) );
        Collect( typeof( string ) ).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public void a_configurable_singleton_is_named_by_its_attribute()
    {
        var r = Collect( typeof( RunnerSettings ), typeof( string ) ).ShouldNotBeNull().ShouldHaveSingleItem();
        r.Kind.ShouldBe( ConfigurableTypeKind.Singleton );
        r.Name.ShouldBe( "Runner" );
        r.DecoratedType.ShouldBe( typeof( RunnerSettings ) );
        r.Type.ShouldBe( typeof( RunnerSettings ) );
    }

    [Test]
    public void the_two_kinds_are_collected_together_ordered_by_name()
    {
        var all = Collect( typeof( RunnerSettings ), typeof( DbServer ) ).ShouldNotBeNull();
        all.Select( c => (c.Name, c.Kind) ).ShouldBe( [("Db", ConfigurableTypeKind.RealObject), ("Runner", ConfigurableTypeKind.Singleton)] );
    }

    [Test]
    public void a_specialization_keeps_the_name_of_its_base_and_is_the_model()
    {
        var r = Collect( typeof( DbServer ), typeof( PooledDbServer ) ).ShouldNotBeNull().ShouldHaveSingleItem();
        r.Name.ShouldBe( "Db" );
        r.DecoratedType.ShouldBe( typeof( DbServer ) );
        r.Type.ShouldBe( typeof( PooledDbServer ) );
        // The specialization alone (its base is not a member of the set).
        Collect( typeof( PooledDbServer ) ).ShouldNotBeNull().ShouldHaveSingleItem().Type.ShouldBe( typeof( PooledDbServer ) );

        // The same rule for a singleton.
        var s = Collect( typeof( RunnerSettings ), typeof( FastRunnerSettings ) ).ShouldNotBeNull().ShouldHaveSingleItem();
        s.Name.ShouldBe( "Runner" );
        s.DecoratedType.ShouldBe( typeof( RunnerSettings ) );
        s.Type.ShouldBe( typeof( FastRunnerSettings ) );
    }

    [Test]
    public void a_specialization_can_not_declare_the_attribute_again()
    {
        CollectFails( "ConfigurableTypesTests.RedeclaringDbServer' declares [ConfigurableRealObject( \"Again\" )] but it specializes '",
                      typeof( DbServer ), typeof( RedeclaringDbServer ) );
        CollectFails( "ConfigurableTypesTests.RedeclaringRunnerSettings' declares [ConfigurableSingleton( \"Fast\" )] but it specializes '",
                      typeof( RedeclaringRunnerSettings ) );
    }

    [Test]
    public void two_leaves_are_an_error()
    {
        CollectFails( "The configurable real object 'Db' (", typeof( DbServer ), typeof( PooledDbServer ), typeof( OtherDbServer ) );
        CollectFails( "has 2 most specialized types:", typeof( DbServer ), typeof( PooledDbServer ), typeof( OtherDbServer ) );
        CollectFails( "The configurable singleton 'Runner' (", typeof( FastRunnerSettings ), typeof( SlowRunnerSettings ) );
    }

    [Test]
    public void the_attribute_and_the_interface_go_together()
    {
        CollectFails( "a configurable real object is an IConfigurableRealObject", typeof( NotAModelServer ) );
        CollectFails( "a configurable real object is an IConfigurableRealObject", typeof( NotARealObjectServer ) );
        CollectFails( "is a configurable real object (IConfigurableRealObject) without a name", typeof( UnnamedServer ) );
        CollectFails( "a configurable singleton is an IConfigurableSingletonAutoService", typeof( NotAServiceSettings ) );
        CollectFails( "is a configurable singleton (IConfigurableSingletonAutoService) without a name", typeof( UnnamedSettings ) );
        CollectFails( "a type has at most one configurable type attribute", typeof( BothKinds ) );
    }

    [Test]
    public void the_most_specialized_type_is_instantiated()
    {
        CollectFails( "is abstract: a configurable real object must be a concrete class", typeof( AbstractServer ) );
        CollectFails( "must have a public parameterless constructor", typeof( NoDefaultConstructorSettings ) );
    }

    [Test]
    public void a_name_is_an_identifier_that_is_not_a_structural_key()
    {
        CollectFails( "the name is the key of its section, an identifier", typeof( BadNameSettings ) );
        CollectFails( "'Apps' is a structural key of an AppContext", typeof( StructuralServer ) );
        CollectFails( "'Types' is a structural key of an App", typeof( AppKeySettings ) );
        CollectFails( "'InstanceCount' is a structural key of an App", typeof( FleetKeySettings ) );
        CollectFails( "'Secrets' is a key that the host reads", typeof( HostKeySettings ) );
    }

    [Test]
    public void a_name_is_unique_among_the_two_kinds()
    {
        CollectFails( "The configurable type name 'db' is declared by '", typeof( DbServer ), typeof( DbSettings ) );
    }

    // A solution folder with a "Backs.Builder" project and the .App/.Host projects of the given Apps.
    static NormalizedPath CreateSolution( string ckonf, params string[] apps )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        File.WriteAllText( root.AppendPart( "Sample.slnx" ), "<Solution />" );
        var builder = root.AppendPart( "Backs.Builder" );
        Directory.CreateDirectory( builder );
        File.WriteAllText( builder.AppendPart( "ckonf.json" ), ckonf );
        foreach( var a in apps )
        {
            Directory.CreateDirectory( root.AppendPart( $"{a}.App" ) );
            Directory.CreateDirectory( root.AppendPart( $"{a}.Host" ) );
        }
        return builder;
    }

    static AppContextConfiguration? Load( NormalizedPath builder ) => AppContextConfiguration.Load( TestHelper.Monitor, builder, "bin/Debug/net10.0", null, out _ );

    static ImmutableConfigurationSection ReadAppSettings( AppConfiguration a )
        => ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( a.HostProjectPath.AppendPart( "appsettings.json" ) ) );

    [Test]
    public void the_root_keys_of_the_AppContext_that_are_not_structural_are_its_real_objects()
    {
        var builder = CreateSolution( """{ "$schema": "s.json", "Db": { "ConnectionString": "Server=." }, "Mail": true, "App": { "Name": "$Back" } }""", "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        app.RealObjectKeys.ShouldBe( ["Db", "Mail"] );
    }

    [TestCase( """{ "Db": 3, "App": { "Name": "$Back" } }""", "Invalid \"Db\" in" )]
    [TestCase( """{ "Db": [], "App": { "Name": "$Back" } }""", "Invalid \"Db\" in" )]
    [TestCase( """{ "RootPath": "Somewhere", "App": { "Name": "$Back" } }""", "Unexpected \"RootPath\" in" )]
    [TestCase( """{ "$LOCK": { "Db:ConnectionString": "Compile" }, "App": { "Name": "$Back" } }""", "is outside the Apps and the configurable real objects" )]
    public void a_root_key_of_the_AppContext_is_a_section_or_true( string ckonf, string expected )
    {
        var builder = CreateSolution( ckonf, "Back" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [TestCase( """{ "ProjectCompileKeys": true, "App": { "Name": "$Back" } }""", "Unknown key 'ProjectCompileKeys' at the root of the AppContext" )]
    [TestCase( """{ "Aspects": { "SqlServer": {} }, "App": { "Name": "$Back" } }""", "Unknown key 'Aspects' at the root of the AppContext" )]
    public void a_root_key_of_the_AppContext_that_is_not_a_real_object_of_an_App_is_an_error( string ckonf, string expected )
    {
        var builder = CreateSolution( ckonf, "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            // The App holds the real object "Db" only.
            app.ProjectRealObjects( TestHelper.Monitor, a => new Dictionary<string, IReadOnlyCollection<string>> { { "Db", ["ConnectionString"] } } )
               .ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void each_App_receives_the_keys_of_its_own_type_and_their_locks()
    {
        var builder = CreateSolution( """
            {
              "Db": {
                "ConnectionString": "Server=.;Database=Db",
                "Pool": 20,
                "$LOCK": { "ConnectionString": "Compile" }
              },
              "Apps": [ { "Name": "$Back1" }, { "Name": "$Back2" }, { "Name": "$Back3" } ]
            }
            """, "Back1", "Back2", "Back3" );
        var app = Load( builder ).ShouldNotBeNull();
        app.RealObjectLocks.Count.ShouldBe( 1 );
        var (back1, back2, back3) = (app.Apps[0], app.Apps[1], app.Apps[2]);
        // $Back1 holds the base type, $Back2 its specialization, $Back3 has no database.
        var keys = new Dictionary<AppConfiguration, IReadOnlyDictionary<string, IReadOnlyCollection<string>>>
        {
            { back1, new Dictionary<string, IReadOnlyCollection<string>> { { "Db", ["ConnectionString"] } } },
            { back2, new Dictionary<string, IReadOnlyCollection<string>> { { "db", ["ConnectionString", "Pool"] } } }
        };
        app.ProjectRealObjects( TestHelper.Monitor, a => keys.GetValueOrDefault( a ) ).ShouldBeTrue();

        // The section is a root key of the App: the path of a value is the same in the AppContext, the App and the host.
        back1.Configuration["Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back1.Configuration["Db:Pool"].ShouldBeNull();
        back2.Configuration["Db:Pool"].ShouldBe( "20" );
        back3.Configuration.TryGetSection( "Db" ).ShouldBeNull();
        back1.ConfigurableTypeKeys.ShouldBe( ["Db"] );
        back3.ConfigurableTypeKeys.ShouldBeEmpty();
        back1.Locks.ShouldHaveSingleItem().ObjectPath.ShouldBe( "ckonf:Apps:0:Db" );
        back3.Locks.ShouldBeEmpty();

        // The section is read at start (the builder declares it): the lock burns the value.
        back1.DeclareInitSection( "Db" );
        back2.DeclareInitSection( "Db" );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        back1.BinPathConfiguration.CompiledValues["Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back2.BinPathConfiguration.CompiledValues["Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back3.BinPathConfiguration.CompiledValues.ShouldBeEmpty();

        // The host reads the same path; a burnt value is not in its file, and a section that the burning empties is
        // not written.
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        ReadAppSettings( back1 ).TryGetSection( "Db" ).ShouldBeNull();
        var projected2 = ReadAppSettings( back2 );
        projected2["Db:Pool"].ShouldBe( "20" );
        projected2["Db:ConnectionString"].ShouldBeNull();
        ReadAppSettings( back3 ).TryGetSection( "Db" ).ShouldBeNull();
    }

    [Test]
    public void a_LOCK_at_the_root_of_the_AppContext_starts_with_the_name_of_a_real_object()
    {
        var builder = CreateSolution( """
            {
              "Db": { "ConnectionString": "Server=.;Database=Db", "Pool": 20 },
              "$LOCK": { "Db:ConnectionString": "Compile" },
              "App": { "Name": "$Back" }
            }
            """, "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        var back = app.Apps.Single();
        app.ProjectRealObjects( TestHelper.Monitor, a => new Dictionary<string, IReadOnlyCollection<string>> { { "Db", ["ConnectionString", "Pool"] } } )
           .ShouldBeTrue();
        var l = back.Locks.ShouldHaveSingleItem();
        l.ObjectPath.ShouldBe( "ckonf:App" );
        l.Pattern.ShouldBe( "Db:ConnectionString" );
        back.DeclareInitSection( "Db" );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        back.BinPathConfiguration.CompiledValues["Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
    }

    [Test]
    public void a_LOCK_of_a_real_object_that_no_App_holds_is_an_error()
    {
        var builder = CreateSolution( """
            {
              "Db": { "ConnectionString": "Server=.;Database=Db", "$LOCK": { "ConnectionString": "Compile" } },
              "App": { "Name": "$Back" }
            }
            """, "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ProjectRealObjects( TestHelper.Monitor, a => null ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "locks a configurable real object that no App of the AppContext holds" ) );
        }
    }

    [Test]
    public void a_key_of_an_App_named_like_a_real_object_that_it_holds_is_an_error()
    {
        var builder = CreateSolution( """
            {
              "Db": { "ConnectionString": "Server=.;Database=Db" },
              "App": { "Name": "$Back", "db": { "Pool": 3 } }
            }
            """, "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ProjectRealObjects( TestHelper.Monitor, a => new Dictionary<string, IReadOnlyCollection<string>> { { "Db", ["ConnectionString"] } } )
               .ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "'Db' is a configurable real object, it is configured by the AppContext" ) );
        }
    }
}
