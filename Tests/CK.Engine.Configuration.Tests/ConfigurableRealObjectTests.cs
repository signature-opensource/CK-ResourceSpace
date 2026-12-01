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
public class ConfigurableRealObjectTests
{
    [ConfigurableRealObject( "Db" )]
    public class DbServer : IRealObject, IConfigurationModel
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
    public abstract class AbstractServer : IRealObject, IConfigurationModel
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

    static IReadOnlyList<ConfigurableRealObject>? Collect( params Type[] types )
        => ConfigurableRealObjects.TryCollect( TestHelper.Monitor, types, out var r ) ? r : null;

    static void CollectFails( string expected, params Type[] types )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            ConfigurableRealObjects.TryCollect( TestHelper.Monitor, types, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ) );
        }
    }

    [Test]
    public void a_configurable_real_object_is_named_by_its_attribute()
    {
        var r = Collect( typeof( DbServer ), typeof( string ) ).ShouldNotBeNull().ShouldHaveSingleItem();
        r.Name.ShouldBe( "Db" );
        r.DecoratedType.ShouldBe( typeof( DbServer ) );
        r.Type.ShouldBe( typeof( DbServer ) );
        r.SectionPath.ShouldBe( "RealObjects:Db" );
        Collect( typeof( string ) ).ShouldNotBeNull().ShouldBeEmpty();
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
    }

    [Test]
    public void a_specialization_can_not_declare_the_attribute_again()
    {
        CollectFails( "'ConfigurableRealObjectTests.RedeclaringDbServer' declares [ConfigurableRealObject( \"Again\" )] but it specializes 'ConfigurableRealObjectTests.DbServer'",
                      typeof( DbServer ), typeof( RedeclaringDbServer ) );
    }

    [Test]
    public void two_leaves_are_an_error()
    {
        CollectFails( "has 2 most specialized types: 'ConfigurableRealObjectTests.OtherDbServer', 'ConfigurableRealObjectTests.PooledDbServer'",
                      typeof( DbServer ), typeof( PooledDbServer ), typeof( OtherDbServer ) );
    }

    [Test]
    public void the_rules_of_the_decorated_class()
    {
        CollectFails( "is abstract: a configurable real object must be a concrete class", typeof( AbstractServer ) );
        CollectFails( "a configurable real object is a real object (IRealObject) that is its own configuration model", typeof( NotAModelServer ) );
        CollectFails( "a configurable real object is a real object (IRealObject) that is its own configuration model", typeof( NotARealObjectServer ) );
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

    [TestCase( """{ "RealObjects": true, "App": {} }""", "\"RealObjects\" in" )]
    [TestCase( """{ "App": { "RealObjects": { "Db": {} } } }""", "the configurable real objects are configured by the AppContext" )]
    public void the_RealObjects_are_an_object_at_the_root( string ckonf, string expected )
    {
        var builder = CreateSolution( ckonf, "Back" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( expected ) );
        }
    }

    [Test]
    public void each_App_receives_the_keys_of_its_own_type_and_their_locks()
    {
        var builder = CreateSolution( """
            {
              "RealObjects": {
                "Db": {
                  "ConnectionString": "Server=.;Database=Db",
                  "Pool": 20,
                  "$LOCK": { "ConnectionString": "Compile" }
                }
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

        back1.Configuration["RealObjects:Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back1.Configuration["RealObjects:Db:Pool"].ShouldBeNull();
        back2.Configuration["RealObjects:Db:Pool"].ShouldBe( "20" );
        back3.Configuration.TryGetSection( "RealObjects" ).ShouldBeNull();
        back1.Locks.ShouldHaveSingleItem().ObjectPath.ShouldBe( "ckonf:Apps:0:RealObjects:Db" );
        back3.Locks.ShouldBeEmpty();

        // The section is read at start (the builder declares it): the lock burns the value.
        back1.DeclareInitSection( "RealObjects:Db" );
        back2.DeclareInitSection( "RealObjects:Db" );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        back1.BinPathConfiguration.CompiledValues["RealObjects:Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back2.BinPathConfiguration.CompiledValues["RealObjects:Db:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
        back3.BinPathConfiguration.CompiledValues.ShouldBeEmpty();

        // The host reads the same path; a burnt value is not in its file.
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var projected1 = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back1.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected1["RealObjects:Db:ConnectionString"].ShouldBeNull();
        var projected2 = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back2.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected2["RealObjects:Db:Pool"].ShouldBe( "20" );
        projected2["RealObjects:Db:ConnectionString"].ShouldBeNull();
        File.ReadAllText( back3.HostProjectPath.AppendPart( "appsettings.json" ) ).ShouldNotContain( "RealObjects" );
    }

    [Test]
    public void a_LOCK_of_a_real_object_that_no_App_holds_is_an_error()
    {
        var builder = CreateSolution( """
            {
              "RealObjects": { "Db": { "ConnectionString": "Server=.;Database=Db", "$LOCK": { "ConnectionString": "Compile" } } },
              "App": {}
            }
            """, "Back" );
        var app = Load( builder ).ShouldNotBeNull();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ProjectRealObjects( TestHelper.Monitor, a => null ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "locks a configurable real object that no App of the AppContext holds" ) );
        }
    }
}
