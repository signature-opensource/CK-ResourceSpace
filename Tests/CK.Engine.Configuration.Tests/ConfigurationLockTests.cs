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
public class ConfigurationLockTests
{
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

    static AppContextConfiguration Load( string ckonf )
    {
        var builder = CreateSolution( ckonf, "Backs" );
        return AppContextConfiguration.Load( TestHelper.Monitor, builder, "bin/Debug/net10.0", null, out _ ).ShouldNotBeNull();
    }

    // What the AppIdentity contributor declares: the party keys are read at start, projected in "CK-AppIdentity"; the
    // local party and the remotes are anchors whose values may come from the "Defaults".
    static void DeclareParty( AppConfiguration a )
    {
        foreach( var k in new[] { "FullName", "Local", "Parties", "Defaults" } )
        {
            a.ProjectInSection( k, "CK-AppIdentity" );
            a.DeclareInitSection( k );
        }
        a.DeclareAnchor( "Local", ["Party"], ["Defaults"] );
        a.DeclareAnchor( "Parties:0", ["Party", "Remote"], ["Defaults"] );
        a.DeclareAnchor( "Parties:1", ["Party", "Remote", "RemoteTemplate", "OpenedRemoteTemplate"], ["Defaults"] );
    }

    const string _party = """
        "FullName": "Sample/$Front",
        "Defaults": { "KeyManagement": { "AutoTrustKey": "Once" } },
        "Local": { "HttpEndpoint": { "Kestrel": { "Endpoints": { "Http": { "Url": "http://*:80" },
                                                                  "Https": { "Url": "https://*:443", "Certificate": { "Path": "c.pfx" } } } } } },
        "Parties": [
          { "PartyName": "$Back", "Address": "tcp:127.0.0.1:3712" },
          { "PartyName": "$Worker-{Name}", "MaxInstanceCount": 5, "KeyManagement": { "Rotation": "10" } }
        ]
        """;

    [Test]
    public void the_LOCK_are_removed_and_a_Compile_value_is_burnt_instead_of_projected()
    {
        var app = Load( $$"""
            {
              "App": {
                {{_party}},
                "$LOCK": { "Parties:[*]:Address": "Compile" },
                "Logging": { "LogLevel": { "Default": "Warning" } }
              }
            }
            """ );
        var front = app.Apps.Single();
        front.Locks.Count.ShouldBe( 1 );
        front.Configuration.TryGetSection( "$LOCK" ).ShouldBeNull();
        DeclareParty( front );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();

        front.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        front.BinPathConfiguration.CompiledValues["CK-AppIdentity:Parties:0:Address"].ShouldBe( "tcp:127.0.0.1:3712" );
        front.BinPathConfiguration.CompiledLocks.ShouldBe( ["CK-AppIdentity:Parties:[*]:Address"] );
        // A value in an array's item is in an object: removed from the projection.
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var text = File.ReadAllText( front.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldNotContain( "$LOCK" );
        text.ShouldNotContain( "tcp:127.0.0.1:3712" );
        text.ShouldContain( "\"PartyName\": \"$Back\"" );
    }

    [Test]
    public void a_LOCK_in_the_Defaults_locks_the_resolved_value_of_every_party_below()
    {
        var app = Load( $$"""
            {
              "App": {
                {{_party}}
              }
            }
            """ );
        var front = app.Apps.Single();
        DeclareParty( front );
        // As written in "Defaults": { "$LOCK": { ... } }.
        front.AddLock( new ConfigurationLockEntry( $"{front.Configuration.Path}:Defaults", "KeyManagement:AutoTrustKey", "Compile" ) );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();

        // Burnt at the path of each party: a party's own key in the deployed file can't override it.
        var values = front.BinPathConfiguration.CompiledValues;
        values["CK-AppIdentity:Local:KeyManagement:AutoTrustKey"].ShouldBe( "Once" );
        values["CK-AppIdentity:Parties:0:KeyManagement:AutoTrustKey"].ShouldBe( "Once" );
        values["CK-AppIdentity:Parties:1:KeyManagement:AutoTrustKey"].ShouldBe( "Once" );
        values.Count.ShouldBe( 3 );
    }

    [Test]
    public void a_package_restriction_requires_its_value_on_the_parties_of_its_kind()
    {
        var app = Load( $$"""
            {
              "App": {
                {{_party}}
              }
            }
            """ );
        var front = app.Apps.Single();
        DeclareParty( front );
        var restriction = new PackageConfigurationLock( "KeyManagementFeatureDriver",
                                                        ["KeyManagement"],
                                                        new ConfigurationLockAttribute( "OpenedRemoteTemplate:AutoTrustKey", ConfigurationLevel.Compile ) { Value = "Never" } );
        app.ApplyLocks( TestHelper.Monitor, a => [restriction] ).ShouldBeTrue();
        // The "Defaults" value ("Once") is replaced on the Opened template only.
        front.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        front.BinPathConfiguration.CompiledValues["CK-AppIdentity:Parties:1:KeyManagement:AutoTrustKey"].ShouldBe( "Never" );

        // An explicit other value is an error.
        var invalid = Load( """
            {
              "App": {
                "FullName": "Sample/$Front",
                "Parties": [ { "PartyName": "$Worker-{Name}", "MaxInstanceCount": 5, "KeyManagement": { "AutoTrustKey": "Always" } } ]
              }
            }
            """ );
        var a = invalid.Apps.Single();
        a.DeclareInitSection( "Parties" );
        a.DeclareAnchor( "Parties:0", ["Party", "OpenedRemoteTemplate"] );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            invalid.ApplyLocks( TestHelper.Monitor, _ => [restriction] ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "\"ckonf:App:Parties:0:KeyManagement:AutoTrustKey\" is 'Always'" ) && t.Contains( "requires 'Never'" ) );
        }
    }

    [Test]
    public void a_package_restriction_of_an_option_applies_in_each_section_of_its_owners()
    {
        var app = Load( """
            {
              "App": {
                "FullName": "Sample/$Front",
                "Local": { "HttpEndpoint": { "ForwardedHeaders": { "KnownProxies": [ "10.0.0.1" ] } }, "Other": { "ForwardedHeaders": { "ForwardLimit": "2" } } }
              }
            }
            """ );
        var front = app.Apps.Single();
        front.ProjectInSection( "Local", "CK-AppIdentity" );
        front.DeclareInitSection( "Local" );
        front.DeclareAnchor( "Local", ["Party"] );
        // An option of two owners: its restriction applies in the two sections.
        var restriction = new PackageConfigurationLock( "ForwardedHeadersOption",
                                                        ["HttpEndpoint:ForwardedHeaders", "Other:ForwardedHeaders"],
                                                        new ConfigurationLockAttribute( "Party:ForwardLimit", ConfigurationLevel.Compile ) );
        app.ApplyLocks( TestHelper.Monitor, a => [restriction] ).ShouldBeTrue();
        var values = front.BinPathConfiguration.CompiledValues;
        values.Count.ShouldBe( 2 );
        values["CK-AppIdentity:Local:Other:ForwardedHeaders:ForwardLimit"].ShouldBe( "2" );
        // Absent in the HttpEndpoint: its absence is burnt (a literal path).
        values.ShouldContainKeyAndValue( "CK-AppIdentity:Local:HttpEndpoint:ForwardedHeaders:ForwardLimit", null );
    }

    [Test]
    public void a_literal_LOCK_on_an_absent_value_burns_its_absence()
    {
        var app = Load( $$"""
            {
              "App": {
                {{_party}},
                "Local": { "$LOCK": { "HttpEndpoint:ForwardedHeaders": "Compile" } }
              }
            }
            """.Replace( "\"Local\": { \"HttpEndpoint\"", "\"LocalX\": { \"HttpEndpoint\"" ) );
        var front = app.Apps.Single();
        DeclareParty( front );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        front.BinPathConfiguration.CompiledValues.ShouldContainKeyAndValue( "CK-AppIdentity:Local:HttpEndpoint:ForwardedHeaders", null );
        front.BinPathConfiguration.CompiledLocks.ShouldContain( "CK-AppIdentity:Local:HttpEndpoint:ForwardedHeaders" );
    }

    [TestCase( "\"Logging:LogLevel:Default\": \"Compile\"", "that no code declares" )]
    [TestCase( "\"Parties:0:Address\": \"Compile\"", "has an index" )]
    [TestCase( "\"Parties:[*]:Address\": \"Never\"", "Invalid level" )]
    [TestCase( "\"Parties:[*]:Address\": \"Run\"", "its code supports Init only" )]
    [TestCase( "\"Name\": \"Init\"", "its code supports Compile only" )]
    public void invalid_LOCK( string entry, string error )
    {
        var app = Load( $$"""
            {
              "App": {
                {{_party}},
                "Logging": { "LogLevel": { "Default": "Warning" } },
                "$LOCK": { {{entry}} }
              }
            }
            """ );
        var front = app.Apps.Single();
        DeclareParty( front );
        front.AddCompileKey( "Name" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ApplyLocks( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( error ) );
        }
    }

    [Test]
    public void the_Compile_values_of_a_model_are_burnt()
    {
        var app = Load( """
            {
              "App": {
                "FullName": "Sample/$Front",
                "Web": { "RequestPath": "/web", "Port": 5000, "Key": { "$SECRET": "WebKey" }, "Build": { "Mode": "Aot" } }
              }
            }
            """ );
        var front = app.Apps.Single();
        // What a contributor does for the [Compile] properties of a model.
        front.AddCompileValue( "Web:RequestPath" );
        front.AddCompileValue( "Web:Key" );
        front.AddCompileValue( "Web:Build" );
        front.CompileKeys.ShouldContain( "Web:RequestPath" );
        var secrets = BuildSecrets.ForDevelopment( new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) { { "WebKey", "k3y" } } );
        app.ApplyLocks( TestHelper.Monitor, secrets: secrets ).ShouldBeTrue();
        var compiled = front.BinPathConfiguration.CompiledValues;
        compiled.Count.ShouldBe( 3 );
        compiled["Web:RequestPath"].ShouldBe( "/web" );
        // A secret is resolved by the build: its value is burnt, never its handle.
        compiled["Web:Key"].ShouldBe( "k3y" );
        front.BurntHandles.ShouldBe( ["Web:Key:$SECRET"] );
        compiled["Web:Build:Mode"].ShouldBe( "Aot" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var appSettings = File.ReadAllText( front.HostProjectPath.AppendPart( "appsettings.json" ) );
        appSettings.ShouldNotContain( "/web" );
        appSettings.ShouldNotContain( "WebKey" );
        appSettings.ShouldNotContain( "k3y" );
        appSettings.ShouldContain( "5000" );
    }

    [Test]
    public void a_LOCK_of_a_Builder_aspect_burns_what_it_projects()
    {
        var app = Load( """
            {
              "Aspects": { "SqlServer": { "DefaultDatabaseConnectionString": "Server=.;Database=Db", "$LOCK": { "DefaultDatabaseConnectionString": "Compile" } } },
              "App": { "FullName": "Sample/$Front" }
            }
            """ );
        app.BuilderLocks.Count.ShouldBe( 1 );
        var front = app.Apps.Single();
        // What the SqlServer aspect does.
        front.ProjectValue( "SqlServer:DefaultDatabaseConnectionString", "Server=.;Database=Db", "ckonf:Aspects:SqlServer:DefaultDatabaseConnectionString" );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        front.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        front.BinPathConfiguration.CompiledValues["SqlServer:DefaultDatabaseConnectionString"].ShouldBe( "Server=.;Database=Db" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        File.ReadAllText( front.HostProjectPath.AppendPart( "appsettings.json" ) ).ShouldNotContain( "Database=Db" );
    }

    [ConfigurationSection( "Host" )]
    public sealed class FakeHost
    {
        [Run]
        public int RunnerCount { get; set; }

        [Run]
        public FakeOptions Options { get; } = new FakeOptions();

        public int NotConfigured { get; set; }
    }

    public sealed class FakeOptions
    {
        [Run]
        public TimeSpan Delay { get; set; }
    }

    [Test]
    public void the_run_properties_of_a_section_and_their_restrictions()
    {
        ConfigurationRunProperty.TryCollect( TestHelper.Monitor, typeof( FakeHost ), out var properties ).ShouldBeTrue();
        // The path in the host's configuration (the run time one), and the one in the "Singletons" of the App.
        properties.Select( p => p.Path ).ShouldBe( ["Host:RunnerCount", "Host:Options:Delay"] );
        properties.Select( p => p.ConfigurationPath ).ShouldBe( ["Singletons:Host:RunnerCount", "Singletons:Host:Options:Delay"] );
        properties[1].ValueType.ShouldBe( typeof( TimeSpan ) );

        var app = Load( """
            {
              "App": {
                "Singletons": { "Host": { "RunnerCount": 3, "Options": { "Delay": "00:00:05" } } },
                "$LOCK": { "Singletons:Host:Options:Delay": "Init" }
              }
            }
            """ );
        var front = app.Apps.Single();
        front.DeclareInitSection( "Singletons:Host" );
        foreach( var p in properties ) front.DeclareRunValue( p.ConfigurationPath );
        app.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        // Restricted to Init: the dynamic configuration doesn't change it (its path in the host).
        front.BinPathConfiguration.LockedRunValues.ShouldBe( ["Host:Options:Delay"] );
        front.BinPathConfiguration.CompiledValues.ShouldBeEmpty();

        // "Run" is accepted on a run value (it changes nothing), "Compile" burns it.
        var other = Load( """
            {
              "App": {
                "Singletons": { "Host": { "RunnerCount": 3 } },
                "$LOCK": { "Singletons:Host:RunnerCount": "Run", "Singletons:Host:Options:Delay": "Compile" }
              }
            }
            """ );
        var o = other.Apps.Single();
        o.DeclareInitSection( "Singletons:Host" );
        foreach( var p in properties ) o.DeclareRunValue( p.ConfigurationPath );
        other.ApplyLocks( TestHelper.Monitor ).ShouldBeTrue();
        o.BinPathConfiguration.LockedRunValues.ShouldBe( ["Host:Options:Delay"] );
        o.BinPathConfiguration.CompiledValues.ShouldContainKeyAndValue( "Host:Options:Delay", null );
    }

    // A singleton that is its own model: its properties have any level.
    [ConfigurationSection( "SelfModel" )]
    [ConfigurationModel]
    public sealed class FakeSelfModel
    {
        [Compile]
        public string? Built { get; init; }

        [Init]
        public string? Started { get; init; }

        [Run]
        public int Changed { get; set; }
    }

    [Test]
    public void the_run_properties_of_a_singleton_that_is_its_own_model_are_its_Run_properties()
    {
        ConfigurationRunProperty.TryCollect( TestHelper.Monitor, typeof( FakeSelfModel ), out var properties ).ShouldBeTrue();
        properties.Select( p => p.ConfigurationPath ).ShouldBe( ["Singletons:SelfModel:Changed"] );
    }

    [TestCase( "Parties:[*]:Address", "Parties:3:Address", true )]
    [TestCase( "Parties:[*]:Address", "Parties:X:Address", false )]
    [TestCase( "Endpoints:*:Url", "endpoints:Http:url", true )]
    [TestCase( "Endpoints:*:Url", "Endpoints:0:Url", false )]
    [TestCase( "Endpoints:Http", "Endpoints:Http:Url", true )]
    [TestCase( "Endpoints:Http:Url", "Endpoints:Http", false )]
    public void the_patterns( string pattern, string path, bool covers )
    {
        ConfigurationPathPattern.TryParse( pattern, out var p, out _ ).ShouldBeTrue();
        p.Covers( path ).ShouldBe( covers );
    }

    [Test]
    public void the_CompiledConfiguration_of_the_run_time()
    {
        var c = new CompiledConfiguration( [new( "Host:Options:Delay", "12" ), new( "Absent", null )], ["Parties:[*]:Address"] );
        c.IsEmpty.ShouldBeFalse();
        c.Values["host:options:DELAY"].ShouldBe( "12" );
        c.Values.ShouldContainKeyAndValue( "Absent", null );
        c.Locks.Select( l => l.Text ).ShouldBe( ["Parties:[*]:Address"] );
        c.IsLocked( "Parties:0:Address:Port" ).ShouldBeTrue();
        c.IsLocked( "Parties:Default:Address" ).ShouldBeFalse();
        CompiledConfiguration.Empty.IsEmpty.ShouldBeTrue();
        CompiledConfiguration.Empty.IsLocked( "Parties:0:Address" ).ShouldBeFalse();
        // A burnt lock can be the exact path of a projected value: its index is computed by the build (literal match).
        var exact = new CompiledConfiguration( [], ["CK-AppIdentity:Parties:2:KeyManagement:AutoTrustKey"] );
        exact.IsLocked( "CK-AppIdentity:Parties:2:KeyManagement:AutoTrustKey" ).ShouldBeTrue();
        exact.IsLocked( "CK-AppIdentity:Parties:1:KeyManagement:AutoTrustKey" ).ShouldBeFalse();
        // The $LOCK authoring rule still refuses an index.
        ConfigurationPathPattern.TryParse( "Parties:0", out _, out _ ).ShouldBeFalse();
        Should.Throw<ArgumentException>( () => new CompiledConfiguration( [], ["Parties::Address"] ) );
    }
}
