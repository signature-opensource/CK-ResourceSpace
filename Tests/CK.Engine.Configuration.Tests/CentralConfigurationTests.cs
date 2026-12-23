using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppBuilder.Tests;

[TestFixture]
public class CentralConfigurationTests
{
    // A repository (a ".git" folder) with its central "ckonf.jsonc" and the given folders.
    static NormalizedPath CreateRepository( string central, params string[] folders ) => CreateRepositoryWithFile( central, "ckonf.jsonc", folders );

    static NormalizedPath CreateRepositoryWithFile( string central, string fileName, params string[] folders )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root.AppendPart( ".git" ) );
        File.WriteAllText( root.AppendPart( fileName ), central );
        foreach( var b in folders ) Directory.CreateDirectory( root.Combine( b ) );
        return root;
    }

    // What the AppIdentity contributor does: it derives the FullName of the Apps from the domain of the solution.
    sealed class DomainContributor : IAppBuilderContributor
    {
        public bool Contribute( IActivityMonitor monitor, AppBuilderContext context ) => true;

        public bool ProjectFromCentral( IActivityMonitor monitor, CentralProjectionContext context )
        {
            var domain = context.Central.Domain;
            if( domain == null ) return true;
            foreach( var a in context.Apps )
            {
                if( !a.Node.ContainsKey( "FullName" ) ) a.Node.Insert( 0, "FullName", $"{domain}/{a.App.Name}/#Dev" );
            }
            return true;
        }
    }

    const string _sample = """
        {
          // The central configuration.
          "Domain": "Sample/Auth3",
          "GlobalDomainPrefix": "Sample",
          "Defaults": {
            "App": {
              "Logging": { "LogLevel": { "Default": "Warning" } },
              "CK-Monitoring": { "GlobalDefaultFilter": "Debug", "GrandOutput": { "Handlers": { "Console": true } } }
            }
          },
          "AppContexts": {
            "Front": {
              "RootPath": "Front",
              "App": {
                "Local": { "HttpEndpoint": { "Urls": "http://localhost:5300" } },
                "CK-Monitoring": { "GlobalDefaultFilter": "Trace" }
              }
            },
            "Backs": {
              "SqlServer": { "DefaultDatabaseConnectionString": "Server=.;Database=Db" },
              "Apps": { "$Back1": {}, "$Back2": { "Logging": false } }
            }
          }
        }
        """;

    [Test]
    public void ckonf_json_is_the_fallback_and_a_generated_file_is_moved_to_ckonf_jsonc()
    {
        // The central file has its former name: it is read.
        var root = CreateRepositoryWithFile( _sample, "ckonf.json", "Front/Front.Builder", "Backs.Builder" );
        var frontBuilder = root.Combine( "Front/Front.Builder" );
        CentralConfiguration.TryLoad( TestHelper.Monitor, frontBuilder, out var central ).ShouldBeTrue();
        central.ShouldNotBeNull().File.LastPart.ShouldBe( "ckonf.json" );
        // A generated file of the former name is moved.
        File.WriteAllText( frontBuilder.AppendPart( "ckonf.json" ), "{}" );
        central.WriteProjection( TestHelper.Monitor, central.FindAppContext( "Front" )!, [] ).ShouldBeTrue();
        File.Exists( frontBuilder.AppendPart( "ckonf.json" ) ).ShouldBeFalse();
        File.ReadAllText( frontBuilder.AppendPart( "ckonf.jsonc" ) ).ShouldStartWith( "// Generated from ../../ckonf.json: do not edit." );
        // Both files is an error.
        File.WriteAllText( root.AppendPart( "ckonf.jsonc" ), _sample );
        using( TestHelper.Monitor.CollectTexts( out var logs ) )
        {
            CentralConfiguration.TryLoad( TestHelper.Monitor, frontBuilder, out central ).ShouldBeFalse();
            logs.ShouldContain( t => t.Contains( "which one is right is unknown" ) );
        }
        central.ShouldBeNull();
    }

    [Test]
    public void the_AppContexts_are_projected_with_the_defaults_of_the_Apps()
    {
        var root = CreateRepository( _sample, "Front/Front.Builder", "Backs.Builder" );
        var frontBuilder = root.Combine( "Front/Front.Builder" );
        CentralConfiguration.TryLoad( TestHelper.Monitor, frontBuilder, out var central ).ShouldBeTrue();
        central.ShouldNotBeNull();
        central.Domain.ShouldBe( "Sample/Auth3" );
        central.RelativeDomain.ShouldBe( "Auth3" );
        central.AppContexts.Select( c => c.Name ).ShouldBe( ["Front", "Backs"] );
        central.AppContexts.Select( c => c.RootPath ).ShouldBe( ["Front", ""] );
        central.AllApps.Select( a => a.Name ).ShouldBe( ["$Front", "$Back1", "$Back2"] );
        central.AllApps.Select( a => a.ProjectName ).ShouldBe( ["Auth3.Front", "Auth3.Back1", "Auth3.Back2"] );

        var front = central.FindAppContextOfBuilder( frontBuilder ).ShouldNotBeNull();
        front.ShouldBeSameAs( central.FindAppContext( "front" ) );
        front.Apps.Single().Name.ShouldBe( "$Front", "The single App is the party of the AppContext's name." );
        front.Apps.Single().AppProjectFolder.ShouldBe( root.Combine( "Front/Auth3.Front.App" ) );
        central.WriteProjection( TestHelper.Monitor, front, [new DomainContributor()] ).ShouldBeTrue();

        var file = frontBuilder.AppendPart( "ckonf.jsonc" );
        var text = File.ReadAllText( file );
        text.ShouldStartWith( "// Generated from ../../ckonf.jsonc: do not edit." );
        var projected = ImmutableConfigurationSection.CreateFromJson( "ckonf", text );
        projected.GetChildren().Select( c => c.Key ).ShouldBe( ["App"], "The RootPath is not projected." );
        projected.GetRequiredSection( "App" ).GetChildren().Select( c => c.Key )
                 .ShouldBe( ["FullName", "Local", "CK-Monitoring", "AppProject", "HostProject", "Logging"] );
        projected["App:FullName"].ShouldBe( "Sample/Auth3/$Front/#Dev" );
        // The projects of the App are relative to the Builder (that doesn't know the domain).
        projected["App:AppProject"].ShouldBe( "../Auth3.Front.App" );
        projected["App:HostProject"].ShouldBe( "../Auth3.Front.Host" );
        // The App wins, the objects are merged.
        projected["App:CK-Monitoring:GlobalDefaultFilter"].ShouldBe( "Trace" );
        projected["App:CK-Monitoring:GrandOutput:Handlers:Console"].ShouldBe( "True" );
        projected["App:Logging:LogLevel:Default"].ShouldBe( "Warning" );
        // The projection without writing it is the written one.
        var computed = central.Project( TestHelper.Monitor, front, [new DomainContributor()] ).ShouldNotBeNull();
        var writtenNode = System.Text.Json.Nodes.JsonNode.Parse( text, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip } );
        System.Text.Json.Nodes.JsonNode.DeepEquals( computed, writtenNode ).ShouldBeTrue();

        // The projection is the configuration of the AppContext for its Builder.
        Directory.CreateDirectory( root.Combine( "Front/Auth3.Front.App" ) );
        Directory.CreateDirectory( root.Combine( "Front/Auth3.Front.Host" ) );
        File.WriteAllText( root.AppendPart( "Sample.slnx" ), "<Solution />" );
        var app = AppContextConfiguration.Load( TestHelper.Monitor, frontBuilder, "bin/Debug/net10.0", null, out var engine ).ShouldNotBeNull();
        app.Apps.Single().Name.ShouldBe( "$Front" );
        engine!.BinPaths.Single().Name.ShouldBe( "Auth3.Front", "The BinPath is named after the .App project." );

        // Unchanged: not written again.
        var written = File.GetLastWriteTimeUtc( file );
        System.Threading.Thread.Sleep( 50 );
        central.WriteProjection( TestHelper.Monitor, front, [new DomainContributor()] ).ShouldBeTrue();
        File.GetLastWriteTimeUtc( file ).ShouldBe( written );
    }

    [Test]
    public void an_App_can_not_redefine_a_sealed_section_of_the_defaults_of_the_Apps()
    {
        const string central = """
            {
              "Defaults": {
                "App": {
                  "Logging": { "LogLevel": { "Default": "Warning", "SealedSection": true } },
                  "CK-Monitoring": { "GlobalDefaultFilter": "Debug", "SealedSection": true },
                  "AppIdentity": { "Defaults": { "HttpEndpoint": { "Port": 1, "SealedSection": true } } }
                }
              },
              "AppContexts": {
                "Front": { "RootPath": "Front", "App": { "Logging": { "Console": true } } },
                "Back": { "RootPath": "Back", "App": { "CK-Monitoring": { "GlobalDefaultFilter": "Trace" } } }
              }
            }
            """;
        var root = CreateRepository( central, "Front/Front.Builder", "Back/Back.Builder" );
        var c = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), central ).ShouldNotBeNull();
        // Not redefined: the seals of "Defaults:App" are not projected (the App is the own section of its readings: a
        // seal there would seal nothing), the ones of a "Defaults" below are (the reader applies them).
        c.WriteProjection( TestHelper.Monitor, c.FindAppContext( "Front" )!, [] ).ShouldBeTrue();
        var projected = ImmutableConfigurationSection.CreateFromJson( "ckonf", File.ReadAllText( root.Combine( "Front/Front.Builder/ckonf.jsonc" ) ) );
        projected["App:Logging:LogLevel:Default"].ShouldBe( "Warning" );
        projected["App:Logging:Console"].ShouldBe( "True" );
        projected["App:Logging:LogLevel:SealedSection"].ShouldBeNull();
        projected["App:CK-Monitoring:GlobalDefaultFilter"].ShouldBe( "Debug" );
        projected["App:CK-Monitoring:SealedSection"].ShouldBeNull();
        projected["App:AppIdentity:Defaults:HttpEndpoint:SealedSection"].ShouldBe( "True" );
        // Redefined: an error, nothing is written.
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.WriteProjection( TestHelper.Monitor, c.FindAppContext( "Back" )!, [] ).ShouldBeFalse();
            texts.ShouldContain( "The App '$Back' can't set 'CK-Monitoring': \"Defaults:App:CK-Monitoring\" is sealed (\"SealedSection\": true)." );
        }
        File.Exists( root.Combine( "Back/Back.Builder/ckonf.jsonc" ) ).ShouldBeFalse();
    }

    [Test]
    public void the_automatic_names_of_the_secrets_are_resolved_by_the_projection()
    {
        const string json = """
            {
              "Domain": "Sample/Auth3",
              "Defaults": { "App": { "Mail": { "Password": { "$SECRET": "(auto)" } } } },
              "AppContexts": {
                "Backs": {
                  "SqlServer": { "Databases": { "histoDB": { "ConnectionString": { "$SECRET": "(auto)", "$DEV_DEFAULT": "Server=." } } } },
                  "Apps": { "$Back1": { "Demo": { "Password": { "$SECRET": "(AUTO)" } } }, "$Back2": { "Demo": { "Password": { "$SECRET": "Shared:Demo" } } } }
                }
              }
            }
            """;
        var root = CreateRepository( json, "Backs.Builder" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldNotBeNull();
        central.WriteProjection( TestHelper.Monitor, central.FindAppContext( "Backs" )!, [] ).ShouldBeTrue();
        var projected = ImmutableConfigurationSection.CreateFromJson( "ckonf", File.ReadAllText( root.Combine( "Backs.Builder/ckonf.jsonc" ) ) );
        projected["SqlServer:Databases:histoDB:ConnectionString:$SECRET"].ShouldBe( "Dev:Sample:Auth3:Backs:SqlServer:Databases:histoDB:ConnectionString" );
        projected["SqlServer:Databases:histoDB:ConnectionString:$DEV_DEFAULT"].ShouldBe( "Server=." );
        projected["Apps:$Back1:Demo:Password:$SECRET"].ShouldBe( "Dev:Sample:Auth3:Backs:Apps:Back1:Demo:Password", "The '$' of the App is dropped." );
        projected["Apps:$Back2:Demo:Password:$SECRET"].ShouldBe( "Shared:Demo", "A chosen name." );
        // The defaults of the Apps share their name.
        projected["Apps:$Back1:Mail:Password:$SECRET"].ShouldBe( "Dev:Sample:Auth3:Defaults:App:Mail:Password" );
        projected["Apps:$Back2:Mail:Password:$SECRET"].ShouldBe( "Dev:Sample:Auth3:Defaults:App:Mail:Password" );

        // The code decides what is optional: an optional handle in the central configuration is an error.
        const string optional = """{ "AppContexts": { "Backs": { "App": { "Demo": { "Password": { "$SECRET?": "A" } } } } } }""";
        root = CreateRepository( optional, "Backs.Builder" );
        central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), optional ).ShouldNotBeNull();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            central.WriteProjection( TestHelper.Monitor, central.FindAppContext( "Backs" )!, [] ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "the code decides whether a secret may be missing (a nullable property), write \"$SECRET\"" ) );
        }
    }

    [Test]
    public void a_multi_App_AppContext_keeps_its_aspects_and_an_App_value_wins_over_the_defaults()
    {
        var root = CreateRepository( _sample, "Front/Front.Builder", "Backs.Builder" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), _sample ).ShouldNotBeNull();
        var backs = central.FindAppContextOfBuilder( root.AppendPart( "Backs.Builder" ) ).ShouldNotBeNull();
        central.WriteProjection( TestHelper.Monitor, backs, [new DomainContributor()] ).ShouldBeTrue();

        var text = File.ReadAllText( root.Combine( "Backs.Builder/ckonf.jsonc" ) );
        text.ShouldStartWith( "// Generated from ../ckonf.jsonc: do not edit." );
        var projected = ImmutableConfigurationSection.CreateFromJson( "ckonf", text );
        projected["SqlServer:DefaultDatabaseConnectionString"].ShouldBe( "Server=.;Database=Db" );
        projected["Apps:$Back1:Name"].ShouldBeNull( "The key is the name." );
        projected["Apps:$Back1:FullName"].ShouldBe( "Sample/Auth3/$Back1/#Dev" );
        projected["Apps:$Back1:AppProject"].ShouldBe( "../Auth3.Back1.App" );
        projected["Apps:$Back1:Logging:LogLevel:Default"].ShouldBe( "Warning" );
        projected["Apps:$Back2:Logging"].ShouldBe( "False", "The App's value wins." );
    }

    [Test]
    public void without_domain_the_projects_are_named_after_the_App_and_an_App_of_a_sub_domain_has_its_segments()
    {
        const string json = """
            { "AppContexts": { "Shop": { "RootPath": "Shops", "Apps": { "$Shop": {}, "Customers.$Acme": {} } } } }
            """;
        var root = CreateRepository( json, "Shops/Shop.Builder" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldNotBeNull();
        central.Domain.ShouldBeNull();
        central.AllApps.Select( a => a.ProjectName ).ShouldBe( ["Shop", "Customers.Acme"] );
        central.AllApps.Last().HostProjectFolder.ShouldBe( root.Combine( "Shops/Customers.Acme.Host" ) );
        central.AppContexts[0].BuilderFolder.ShouldBe( root.Combine( "Shops/Shop.Builder" ) );
    }

    [TestCase( "Worker", "$Worker" )]
    [TestCase( "CK.Ng.Admin.Sample", "CK.Ng.Admin.$Sample" )]
    public void the_single_App_is_the_AppContext_name_with_its_party( string appContext, string app )
    {
        var json = $$"""{ "AppContexts": { "{{appContext}}": { "App": {} } } }""";
        var root = CreateRepository( json );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldNotBeNull();
        central.AllApps.Single().Name.ShouldBe( app );
        central.AllApps.Single().ProjectName.ShouldBe( appContext );
    }

    [Test]
    public void a_root_key_that_no_contributor_claims_is_an_error()
    {
        var json = _sample.Replace( "\"Defaults\"", "\"Servers\": [], \"Defaults\"" );
        var root = CreateRepository( json, "Front/Front.Builder", "Backs.Builder" );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldNotBeNull();
        var front = central.AppContexts[0];
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            central.WriteProjection( TestHelper.Monitor, front, [] ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "Unknown key 'Servers'" ) );
        }
        File.Exists( root.Combine( "Front/Front.Builder/ckonf.jsonc" ) ).ShouldBeFalse();
    }

    [Test]
    public void the_configurator_root_key_is_accepted_and_ignored()
    {
        var central = """{ "$configurator": { "World": "https://github.com/CK-Build/CK-Stack", "Version": "1.0.0" },"""
                      + _sample.Substring( _sample.IndexOf( '{' ) + 1 );
        var root = CreateRepository( central, "Front/Front.Builder", "Backs.Builder" );
        var c = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), central ).ShouldNotBeNull();
        c.WriteProjection( TestHelper.Monitor, c.AppContexts[0], [new DomainContributor()] ).ShouldBeTrue();
        File.ReadAllText( root.Combine( "Front/Front.Builder/ckonf.jsonc" ) ).ShouldNotContain( CentralConfiguration.ConfiguratorKey );
    }

    [Test]
    public void without_central_configuration_nothing_happens()
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root.AppendPart( ".git" ) );
        Directory.CreateDirectory( root.AppendPart( "X.Builder" ) );
        CentralConfiguration.TryLoad( TestHelper.Monitor, root.AppendPart( "X.Builder" ), out var central ).ShouldBeTrue();
        central.ShouldBeNull();
    }

    [TestCase( """{ "AppContexts": { "X": { "RootPath": "../Outside", "App": {} } } }""", "downward only" )]
    [TestCase( """{ "AppContexts": { "X": { "RootPath": "A/./B", "App": {} } } }""", "downward only" )]
    [TestCase( """{ "AppContexts": { "X": { "RootPath": "C:/X", "App": {} } } }""", "downward only" )]
    [TestCase( """{ "AppContexts": { "$X": { "App": {} } } }""", "Invalid AppContext name '$X'" )]
    [TestCase( """{ "AppContexts": { "A": { "Apps": { "$X": {} } }, "B": { "Apps": { "$x": {} } } } }""", "the names of the Apps are unique in the solution" )]
    [TestCase( """{ "AppContexts": { "X": { "Apps": { "$A": {}, "$a": {} } } } }""", "Duplicate key 'AppContexts:X:Apps:$a'" )]
    [TestCase( """{ "AppContexts": { "X": { "Apps": { "A": {} } } } }""", "the name of an App is its party name" )]
    [TestCase( """{ "AppContexts": { "X": { "Apps": { "$A.B": {} } } } }""", "the name of an App is its party name" )]
    [TestCase( """{ "AppContexts": { "X": { } } }""", "must define its App" )]
    [TestCase( """{ "AppContexts": { } }""", "must define \"AppContexts\"" )]
    [TestCase( """{ "Defaults": { "Builder": {} }, "AppContexts": { "X": { "App": {} } } }""", "Invalid \"Defaults:Builder\"" )]
    [TestCase( """{ "Domain": "Sample.Auth3", "AppContexts": { "X": { "App": {} } } }""", "Invalid \"Domain\"" )]
    [TestCase( """{ "Domain": "Sample/Auth3", "GlobalDomainPrefix": "Other", "AppContexts": { "X": { "App": {} } } }""", "Invalid \"GlobalDomainPrefix\"" )]
    [TestCase( """{ "GlobalDomainPrefix": "Sample", "AppContexts": { "X": { "App": {} } } }""", "requires a \"Domain\"" )]
    public void invalid_central_configurations_are_errors( string json, string expected )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }
}
