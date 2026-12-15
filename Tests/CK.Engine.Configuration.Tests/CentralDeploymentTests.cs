using CK.Core;
using CK.Packaging.Abstractions;
using CK.Setup;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppBuilder.Tests;

[TestFixture]
public class CentralDeploymentTests
{
    const string _central = """
        {
          "Domain": "Sample/Auth3",
          "Defaults": { "App": { "Logging": { "LogLevel": { "Default": "Warning" } } } },
          "AppContexts": {
            "Front": {
              "RootPath": "Front",
              "App": {
                "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "http://localhost:5300" } } },
                "Demo": { "Password": "pass" },
                "$PER_DEPLOYMENT": [ "Demo" ]
              }
            }
          },
          "Servers": [ { "Name": "Auth3", "Address": "tcp:127.0.0.1:37300", "AutoTrustKey": "Once" } ],
          "$PER_DEPLOYMENT": [ "Servers:[*]:AutoTrustKey" ]
        }
        """;

    // A solution: its central "ckonf.jsonc" and the "ckonf.jsonc" of its deployments (by their path in "Deployment").
    static CentralConfiguration Create( string central, params (string Path, string Overlay)[] deployments )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        var file = root.AppendPart( CKonfFile.FileName );
        File.WriteAllText( file, central );
        foreach( var (path, overlay) in deployments )
        {
            var folder = root.AppendPart( CentralDeployment.FolderName ).Combine( path );
            Directory.CreateDirectory( folder );
            if( overlay != null ) File.WriteAllText( folder.AppendPart( CKonfFile.FileName ), overlay );
        }
        return CentralConfiguration.Parse( TestHelper.Monitor, file, central ).ShouldNotBeNull();
    }

    static IReadOnlyList<CentralDeployment> Load( CentralConfiguration central )
    {
        CentralDeployment.TryLoad( TestHelper.Monitor, central, out var deployments ).ShouldBeTrue();
        return deployments;
    }

    static void ShouldFail( CentralConfiguration central, string message )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            CentralDeployment.TryLoad( TestHelper.Monitor, central, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( message ) );
        }
    }

    [Test]
    public void the_markers_are_removed_from_the_central_configuration()
    {
        var central = Create( _central );
        central.PerDeploymentMarkers.Select( m => (m.ObjectPath, m.Pattern) )
               .ShouldBe( [("AppContexts:Front:App", "Demo"), ("", "Servers:[*]:AutoTrustKey")], ignoreOrder: true );
        central.Configuration.AsEnumerable().ShouldNotContain( kv => kv.Key.Contains( "$PER_DEPLOYMENT" ) );
        central.AppContexts.Single().Configuration["App:Demo:Password"].ShouldBe( "pass" );
    }

    [Test]
    public void the_folders_are_the_identity_of_the_deployments_and_the_overlays_are_merge_patches()
    {
        var central = Create( _central,
                              ("#Production", """
                                    {
                                      "AppContexts": { "Front": { "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "https://*:443" } } }, "Demo": null } } },
                                      "Servers": [ { "Name": "Auth3", "Address": "tcp:auth3:37300", "AutoTrustKey": "Never" } ]
                                    }
                                    """),
                              ("#Staging", """{ "$BASE": "#Production", "Defaults": { "App": { "Logging": null } } }"""),
                              ("Paris/Shop/#Production", """{ "AppContexts": { "Front": { "App": { "Demo": { "Password": "other" } } } } }"""),
                              ("Assets/#Production", null!),
                              ("Docs", null!),
                              (".build/Production/#Ignored", null!) );
        var deployments = Load( central );
        deployments.Select( d => d.Name ).ShouldBe( ["#Production", "#Staging", "Paris/Shop/#Production"] );

        var production = deployments[0];
        production.Configuration.Configuration["Domain"].ShouldBe( "Sample/Auth3" );
        production.Configuration.Configuration["Environment"].ShouldBe( "#Production" );
        production.Configuration.Configuration["AppContexts:Front:App:AppIdentity:Local:HttpEndpoint:Urls"].ShouldBe( "https://*:443" );
        production.Configuration.Configuration.TryGetSection( "AppContexts:Front:App:Demo" ).ShouldBeNull();
        production.Configuration.Configuration["Defaults:App:Logging:LogLevel:Default"].ShouldBe( "Warning" );

        var staging = deployments[1];
        staging.Base.ShouldBeSameAs( production );
        staging.Configuration.Configuration["Environment"].ShouldBe( "#Staging" );
        staging.Configuration.Configuration["Servers:0:Address"].ShouldBe( "tcp:auth3:37300" );
        staging.Configuration.Configuration.TryGetSection( "Defaults:App:Logging" ).ShouldBeNull();

        var paris = deployments[2];
        paris.Configuration.Configuration["Domain"].ShouldBe( "Paris/Shop" );
        paris.Configuration.Configuration["AppContexts:Front:App:Demo:Password"].ShouldBe( "other" );
        paris.Configuration.Configuration["AppContexts:Front:App:AppIdentity:Local:HttpEndpoint:Urls"].ShouldBe( "http://localhost:5300" );

        // The merged file is written when it changes.
        staging.WriteMergedFile( TestHelper.Monitor, central ).ShouldBeTrue();
        var merged = staging.Folder.AppendPart( CentralDeployment.MergedFileName );
        var text = File.ReadAllText( merged );
        text.ShouldStartWith( "// Generated from ckonf.jsonc, Deployment/#Production/ckonf.jsonc, Deployment/#Staging/ckonf.jsonc (from the root of the solution): do not edit." );
        text.ShouldNotContain( "$PER_DEPLOYMENT" );
        text.ShouldNotContain( "$BASE" );
        var time = File.GetLastWriteTimeUtc( merged );
        staging.WriteMergedFile( TestHelper.Monitor, central ).ShouldBeTrue();
        File.GetLastWriteTimeUtc( merged ).ShouldBe( time );
    }

    [Test]
    public void a_deployment_has_no_development_default()
    {
        var central = Create( _central.Replace( "\"Demo\": { \"Password\": \"pass\" }",
                                                "\"Demo\": { \"Password\": { \"$SECRET\": \"Demo:Password\", \"$DEV_DEFAULT\": \"pass\" } }" ),
                              ("#Production", """{ "AppContexts": { "Front": { "App": { "Demo": { "Password": { "$SECRET": "Demo:Password" } } } } } }""") );
        central.AppContexts.Single().Configuration["App:Demo:Password:$DEV_DEFAULT"].ShouldBe( "pass" );
        var production = Load( central ).Single();
        production.Merged.ToJsonString().ShouldNotContain( "$DEV_DEFAULT" );
        production.Configuration.Configuration["AppContexts:Front:App:Demo:Password:$SECRET"].ShouldBe( "Demo:Password" );
        production.WriteMergedFile( TestHelper.Monitor, central ).ShouldBeTrue();
        File.ReadAllText( production.Folder.AppendPart( CentralDeployment.MergedFileName ) ).ShouldNotContain( "$DEV_DEFAULT" );
    }

    [Test]
    public void the_values_per_deployment_are_written_by_the_deployment_itself()
    {
        var central = Create( _central,
                              ("#Production", """
                                    {
                                      "AppContexts": { "Front": { "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "https://*:443" } } }, "Demo": null } } },
                                      "Servers": [ { "Name": "Auth3", "Address": "tcp:auth3:37300", "AutoTrustKey": "Never" } ]
                                    }
                                    """),
                              ("#Staging", """{ "$BASE": "#Production" }""") );
        var deployments = Load( central );
        var appKeys = new Dictionary<string, IReadOnlyList<(string, string)>>
        {
            { "$Front", [("AppIdentity:Local:HttpEndpoint:Urls", "[ConfigurationPerDeployment( \"Party:Urls\" )] of 'HttpEndpointFeatureDriver'"), ("Logging:LogLevel:Default", "a test")] }
        };
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            // The "Defaults:App" value is inherited by the App: not written by #Production.
            deployments[0].CheckPerDeployment( TestHelper.Monitor, central, "Front", appKeys ).ShouldBeFalse();
            texts.Count( t => t.Contains( "inherits" ) ).ShouldBe( 1 );
            texts.ShouldContain( t => t.Contains( "The deployment '#Production' inherits \"Defaults:App:Logging:LogLevel:Default\" (a test)" ) );
        }
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            // #Staging writes nothing: everything it inherits from #Production is an error.
            deployments[1].CheckPerDeployment( TestHelper.Monitor, central, "Front", appKeys ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "inherits \"Servers:0:AutoTrustKey\" (\"$PER_DEPLOYMENT\" of" ) );
            texts.ShouldContain( t => t.Contains( "inherits \"AppContexts:Front:App:AppIdentity:Local:HttpEndpoint:Urls\" ([ConfigurationPerDeployment" ) );
            // "Demo" is removed by #Production: nothing to inherit.
            texts.ShouldNotContain( t => t.Contains( "App:Demo" ) );
        }
        // Without the "Defaults:App" key, #Production is fine: its array of servers replaces the central one whole.
        deployments[0].CheckPerDeployment( TestHelper.Monitor, central, "Front", new Dictionary<string, IReadOnlyList<(string, string)>> { { "$Front", [("AppIdentity:Local:HttpEndpoint:Urls", "x")] } } )
                      .ShouldBeTrue();
    }

    [TestCase( """{ "Domain": "X" }""", "\"Domain\" can't be written" )]
    [TestCase( """{ "GlobalDomainPrefix": "X" }""", "\"GlobalDomainPrefix\" can't be written" )]
    [TestCase( """{ "$BASE": "#Unknown" }""", "there is no such deployment" )]
    [TestCase( """{ "$BASE": 3 }""", "Invalid \"$BASE\"" )]
    [TestCase( """{ "$PER_DEPLOYMENT": "Demo" }""", "an array of patterns" )]
    [TestCase( """{ "AppContexts": null }""", "must define \"AppContexts\"" )]
    public void invalid_overlays( string overlay, string message )
    {
        ShouldFail( Create( _central, ("#Production", overlay) ), message );
    }

    [Test]
    public void invalid_deployments()
    {
        ShouldFail( Create( _central, ("#A", """{ "$BASE": "#B" }"""), ("#B", """{ "$BASE": "#A" }""") ), "overlay each other" );
        ShouldFail( Create( _central, ("#Dev", "{}") ), "the development (\"#Dev\") is the central configuration" );
        ShouldFail( Create( _central, ("Sample/Auth3/#Production", "{}") ), "spells the central domain 'Sample/Auth3'" );
        ShouldFail( Create( _central, ("Paris.Shop/#Production", "{}") ), "a part of a domain has no '.'" );
        ShouldFail( Create( _central, ("#Production", null!) ), "has no 'ckonf.jsonc'" );
    }

    [TestCase( "#Production", null, "Sample/Auth3" )]
    [TestCase( "Paris/Shop/#Staging", null, "Paris/Shop" )]
    [TestCase( "#", "the environment of a deployment is a name after the '#'", null )]
    [TestCase( "Production", "the environment of a deployment is a name after the '#'", null )]
    [TestCase( "#development", "the development (\"#Dev\")", null )]
    [TestCase( "#Prod.1", "no other '#', no '.'", null )]
    [TestCase( "Paris//#Staging", "a part of a domain is a name", null )]
    [TestCase( "#Paris/#Staging", "a part of a domain is a name", null )]
    [TestCase( "Assets/#Staging", "the folder of the assets", null )]
    [TestCase( "Paris.Shop/#Staging", "a part of a domain has no '.'", null )]
    [TestCase( "sample/auth3/#Staging", "spells the central domain 'sample/auth3'", null )]
    public void ValidateName_is_the_rule_of_the_deployment_folders( string name, string? error, string? domain )
    {
        var e = CentralDeployment.ValidateName( name, "Sample/Auth3", out var d, out var environment );
        if( error == null )
        {
            e.ShouldBeNull();
            d.ShouldBe( domain );
            environment.ShouldBe( name.Split( '/' )[^1] );
        }
        else
        {
            e.ShouldNotBeNull().ShouldContain( error );
        }
    }

    [Test]
    public void DiscoverFolders_returns_the_invalid_folders_with_their_error()
    {
        var central = Create( _central, ("#Production", "{}"), ("Paris.Shop/#Staging", "{}"), ("Assets/#Production", "{}"), (".build/#X", "{}") );
        var folders = CentralDeployment.DiscoverFolders( central.RootFolder, "Sample/Auth3" );
        folders.Select( f => (f.Name, f.Error == null) ).ShouldBe( [("#Production", true), ("Paris.Shop/#Staging", false)] );
        folders[0].Folder.ShouldBe( central.RootFolder.Combine( "Deployment/#Production" ) );
    }

    [Test]
    public void FindInheritedValues_is_the_rule_of_CheckPerDeployment_as_data()
    {
        var merged = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse( """
            {
              "Defaults": { "App": { "Port": 1 } },
              "AppContexts": { "B": { "App": { "Local": { "Urls": "x", "Other": [ 1, 2 ] } } } },
              "Demo": { "A": 1, "B": 2 },
              "Db": { "Cs": { "$SECRET": "Db", "$DEV_DEFAULT": "Integrated Security=True" } }
            }
            """ )!;
        // The development default of a handle is not a value of a deployment: writing the handle is enough.
        var overlay = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse( """{ "AppContexts": { "B": { "App": { "Local": { "Other": [ 3 ] } } } }, "Demo": { "A": 3 }, "Db": { "Cs": { "$SECRET": "Prod:Db" } } }""" )!;
        var inherited = CentralDeployment.FindInheritedValues( merged,
                                                               overlay,
                                                               [
                                                                   new PerDeploymentPattern( "", "Demo", "marker" ),
                                                                   new PerDeploymentPattern( "", "Db:Cs", "secret" ),
                                                                   new PerDeploymentPattern( "AppContexts:B:App", "Local:*", "app", IsApp: true ),
                                                                   new PerDeploymentPattern( "AppContexts:B:App", "Port", "port", IsApp: true ),
                                                                   new PerDeploymentPattern( "", "Demo:B", "again" ),
                                                                   new PerDeploymentPattern( "", "[", "invalid" )
                                                               ],
                                                               out var invalid );
        inherited.ShouldBe( [new InheritedPerDeploymentValue( "Demo:B", "marker" ),
                             new InheritedPerDeploymentValue( "AppContexts:B:App:Local:Urls", "app" ),
                             new InheritedPerDeploymentValue( "Defaults:App:Port", "port" )] );
        invalid.Count.ShouldBe( 1 );
        invalid[0].ShouldContain( "'[' (invalid)" );
    }

    [Test]
    public void the_package_declarations_are_App_patterns_on_the_anchors_and_their_fallbacks()
    {
        var engine = new EngineConfiguration();
        var app = new AppConfiguration( "Front", "C:/Front.App", "C:/Front.Host", ImmutableConfigurationSection.CreateFromJson( "Apps", "Front", "{}" ), engine.FirstBinPath );
        app.DeclareSectionKinds( "AppIdentity:Local", ["Party"], ["AppIdentity:Defaults"] );
        app.DeclareSectionKinds( "AppIdentity:Remotes:Back", ["Party", "Remote"], ["AppIdentity:Defaults"] );
        app.AddPerDeploymentKey( "AppIdentity:StoreRootPath" );
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor,
                                                          app,
                                                          [new PackageConfigurationPerDeployment( "HttpEndpointFeatureDriver", ["HttpEndpoint"], "Party:Urls" )],
                                                          [],
                                                          out var keys ).ShouldBeTrue();
        keys.Select( k => k.Pattern ).ShouldBe( ["AppIdentity:StoreRootPath", "AppIdentity:Local:HttpEndpoint:Urls", "AppIdentity:Defaults:HttpEndpoint:Urls", "AppIdentity:Remotes:Back:HttpEndpoint:Urls"] );
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, app, [new PackageConfigurationPerDeployment( "X", ["X"], "Urls" )], [], out _ )
                               .ShouldBeFalse();
        // A kind of anchors that no contributor declares.
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, app, [new PackageConfigurationPerDeployment( "X", ["X"], "Parti:Urls" )], [], out _ )
                               .ShouldBeFalse();
    }

    [Test]
    public void the_party_keys_are_App_patterns_on_the_anchors_of_their_kind()
    {
        var engine = new EngineConfiguration();
        var app = new AppConfiguration( "Front", "C:/Front.App", "C:/Front.Host", ImmutableConfigurationSection.CreateFromJson( "Apps", "Front", "{}" ), engine.FirstBinPath );
        app.DeclareSectionKinds( "AppIdentity:Local", ["Party"], ["AppIdentity:Defaults"] );
        app.DeclareSectionKinds( "AppIdentity:Remotes:Back", ["Party", "Remote"], ["AppIdentity:Defaults"] );
        app.DeclareSectionKinds( "AppIdentity:Remotes:Workers", ["Party", "Remote", "RemoteTemplate"] );
        app.AddPerDeploymentPartyKey( "Remote", "Address" );
        app.AddPerDeploymentPartyKey( "remote", "address" );
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, app, [], [], out var keys ).ShouldBeTrue();
        // One pattern per remote (a member, not an item): its own path, then its fallbacks.
        keys.Select( k => k.Pattern ).ShouldBe( ["AppIdentity:Remotes:Back:Address", "AppIdentity:Defaults:Address", "AppIdentity:Remotes:Workers:Address"] );
    }

    [Test]
    public void the_size_of_a_fleet_is_per_deployment()
    {
        var engine = new EngineConfiguration();
        var fleet = new AppConfiguration( "Trolley",
                                          "C:/Trolley.App",
                                          "C:/Trolley.Host",
                                          ImmutableConfigurationSection.CreateFromJson( "Apps", "Trolley", """{ "AppIdentity": { "FullName": "Sample/$Trolley-{Index}" }, "InstanceCount": 2 }""" ),
                                          engine.FirstBinPath );
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, fleet, [], [], out var keys ).ShouldBeTrue();
        keys.Select( k => k.Pattern ).ShouldBe( ["InstanceCount", "Instances", "MaxInstanceCount"] );

        var single = new AppConfiguration( "Front", "C:/Front.App", "C:/Front.Host", ImmutableConfigurationSection.CreateFromJson( "Apps", "Front", "{}" ), engine.FirstBinPath );
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, single, [], [], out keys ).ShouldBeTrue();
        keys.ShouldBeEmpty();
    }

    [Test]
    public void merge_patch_follows_RFC_7396()
    {
        var target = System.Text.Json.Nodes.JsonNode.Parse( """{ "a": "b", "c": { "d": "e", "f": "g" }, "arr": [1, 2] }""",
                                                             new System.Text.Json.Nodes.JsonNodeOptions { PropertyNameCaseInsensitive = true } );
        var patch = System.Text.Json.Nodes.JsonNode.Parse( """{ "A": "z", "c": { "f": null, "h": [ { "i": 1 } ] }, "arr": [3] }""" );
        CentralDeployment.MergePatch( target, patch )!.ToJsonString()
                         .ShouldBe( """{"a":"z","c":{"d":"e","h":[{"i":1}]},"arr":[3]}""" );
    }

    [Test]
    public void a_deployment_overrides_one_App_of_an_AppContext_with_several_Apps()
    {
        // "Apps" is keyed by the App names: the overlay (a merge patch) changes one App, the other one is kept.
        var central = Create( """
                              {
                                "Domain": "Sample",
                                "AppContexts": {
                                  "Backs": { "Apps": { "$Back1": { "Urls": "http://localhost:5401", "Console": true }, "$Back2": { "Urls": "http://localhost:5402" } } }
                                }
                              }
                              """,
                              ("#Production", """{ "AppContexts": { "Backs": { "Apps": { "$back1": { "Urls": "https://back1.example.com" } } } } }""") );
        var production = Load( central ).Single();
        var apps = production.Configuration.AppContexts.Single().Apps;
        apps.Select( a => a.Name ).ShouldBe( ["$Back1", "$Back2"] );
        apps[0].Configuration["Urls"].ShouldBe( "https://back1.example.com" );
        apps[0].Configuration["Console"].ShouldBe( "True" );
        apps[1].Configuration["Urls"].ShouldBe( "http://localhost:5402" );
    }

    const string _twoAppContexts = """
        {
          "Domain": "Sample/Auth3",
          "Deployment": { "Publish": { "SelfContained": false, "PublishSingleFile": true, "InvariantGlobalization": null } },
          "AppContexts": {
            "Front": { "RootPath": "Front", "App": { "AppProject": "Other/Front.App", "HostProject": "Front.Host" } },
            "Auth3": { "RootPath": "Auth3", "App": {} }
          }
        }
        """;

    [Test]
    public void the_settings_of_the_deployments_and_their_asset_names()
    {
        var central = Create( _twoAppContexts,
                              ("#Production", """
                                    {
                                      "Deployment": {
                                        "AppContexts": [ "Front" ],
                                        "SingleZipAsset": true,
                                        "Publish": { "RuntimeIdentifier": "linux-x64", "PublishSingleFile": null },
                                        "Apps": { "$front": { "Publish": { "SelfContained": true, "TieredPGO": 1, "RuntimeIdentifier": "" },
                                                              "Packages": [ "Some.Extension", "Other_Extension", "some.extension" ] } }
                                      }
                                    }
                                    """),
                              ("Paris/Shop/#Staging", "{}") );
        var deployments = Load( central );
        var production = deployments.Single( d => d.Name == "#Production" );
        production.Settings.AppContexts.ShouldBe( ["Front"] );
        // The central defaults, the overlay (null removes an inherited property), then the App ("" resets one).
        production.Settings.Publish.OrderBy( kv => kv.Key ).Select( kv => $"{kv.Key}={kv.Value}" )
                  .ShouldBe( ["RuntimeIdentifier=linux-x64", "SelfContained=false"] );
        production.Settings.GetPublishProperties( "$Front" ).Select( p => $"{p.Name}={p.Value}" )
                  .ShouldBe( ["RuntimeIdentifier=", "SelfContained=true", "TieredPGO=1"] );
        production.Settings.GetPublishProperties( "$Auth3" ).Select( p => $"{p.Name}={p.Value}" )
                  .ShouldBe( ["RuntimeIdentifier=linux-x64", "SelfContained=false"] );
        // The packages that the deployment adds to an App (once each).
        production.Settings.GetPackages( "$Front" ).ShouldBe( ["Some.Extension", "Other_Extension"] );
        production.Settings.GetPackages( "$Auth3" ).ShouldBeEmpty();
        production.DeployedAppContexts.Select( c => c.Name ).ShouldBe( ["Front"] );
        production.AssetName.ShouldBe( "Production" );
        production.GetAssetFolder( central.AllApps.First() ).ShouldBe( "Production/Sample.Auth3.Front", "Named after the projects of the App." );
        production.Environment.ShouldBe( "#Production" );

        var staging = deployments.Single( d => d.Name == "Paris/Shop/#Staging" );
        staging.Settings.AppContexts.ShouldBeNull();
        staging.Settings.GetPackages( "$Front" ).ShouldBeEmpty();
        staging.Settings.GetPublishProperties( "$Front" ).Select( p => $"{p.Name}={p.Value}" )
               .ShouldBe( ["PublishSingleFile=true", "SelfContained=false"] );
        staging.DeployedAppContexts.Select( c => c.Name ).ShouldBe( ["Front", "Auth3"] );
        staging.AssetName.ShouldBe( "Paris.Shop.Staging" );
        staging.GetAssetFolder( central.AllApps.First() ).ShouldBe( "Paris.Shop.Staging-Sample.Auth3.Front" );
        staging.Environment.ShouldBe( "#Staging" );

        // Where the build of a deployment generates the Builders and the hosts (CK.AppDeployment).
        var front = central.AllApps.First();
        var root = central.RootFolder;
        CentralDeployment.GetWorkFolder( root, staging.Name ).ShouldBe( root.Combine( "Deployment/.build/Paris.Shop.Staging" ) );
        CentralDeployment.GetGeneratedBuilderFolder( staging.Name, front.AppContext )
                         .ShouldBe( root.Combine( "Deployment/.build/Paris.Shop.Staging" ).Combine( front.AppContext.BuilderFolder.RemovePrefix( root ) ) );
        CentralDeployment.GetGeneratedHostFolder( staging.Name, front )
                         .ShouldBe( CentralDeployment.GetGeneratedBuilderFolder( staging.Name, front.AppContext ).RemoveLastPart().AppendPart( front.HostProjectFolder.LastPart ) );
    }

    [TestCase( """{ "Deployment": { "AppContexts": [ "Nope" ] } }""", "Invalid AppContext '\"Nope\"'" )]
    [TestCase( """{ "Deployment": { "Publish": { "Bad Name": 1 } } }""", "Invalid MSBuild property name 'Bad Name'" )]
    [TestCase( """{ "Deployment": { "SingleZipAsset": "yes" } }""", "Invalid \"Deployment:SingleZipAsset\"" )]
    [TestCase( """{ "Deployment": { "Publish": { "X": [ 1 ] } } }""", "Invalid value of 'X'" )]
    [TestCase( """{ "Deployment": { "Apps": { "$Nope": { "Publish": {} } } } }""", "Unknown App '$Nope'" )]
    [TestCase( """{ "Deployment": { "Apps": { "$Front": { "Other": {} } } } }""", "an object with \"Publish\" and \"Packages\" is expected" )]
    [TestCase( """{ "Deployment": { "Apps": { "$Front": { "Packages": "Some.Extension" } } } }""", "an array of package identifiers is expected" )]
    [TestCase( """{ "Deployment": { "Apps": { "$Front": { "Packages": [ "Some.Extension@1.0.0" ] } } } }""", "a package identifier is expected, without version" )]
    [TestCase( """{ "Deployment": { "Apps": { "$Front": { "Packages": [ 1 ] } } } }""", "Invalid package '1'" )]
    [TestCase( """{ "Deployment": { "Other": 1 } }""", "Unknown key \"Deployment:Other\"" )]
    [TestCase( """{ "Deployment": [] }""", "an object is expected" )]
    public void invalid_settings( string overlay, string message )
    {
        ShouldFail( Create( _twoAppContexts, ("#Production", overlay) ), message );
    }

    [Test]
    public void the_manifest_of_a_fleet_lists_its_instances()
    {
        var production = Load( Create( _twoAppContexts, ("#Production", "{}") ) ).Single();
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        File.WriteAllText( root.AppendPart( "Sample.slnx" ), "<Solution />" );
        var builder = root.AppendPart( "Backs.Builder" );
        Directory.CreateDirectory( builder );
        File.WriteAllText( builder.AppendPart( "ckonf.jsonc" ), """
            {
              "App": {
                "InstanceCount": 2,
                "MaxInstanceCount": 4,
                "AppIdentity": { "FullName": "Sample/$Backs-{Name}/#Production", "Local": { "Port": "tcp:0.0.0.0:{38000+Index}" } },
                "Db": { "$SECRET": "Db" },
                "Key": { "$SECRET": "Backs:{Name}:Key" },
                "Ticket": { "$SECRET?": "Enlist:{Name}" },
                "Other": { "$SECRET?": "Db" }
              }
            }
            """ );
        Directory.CreateDirectory( root.AppendPart( "Backs.App" ) );
        Directory.CreateDirectory( root.AppendPart( "Backs.Host" ) );
        var app = AppContextConfiguration.Load( TestHelper.Monitor, builder, "bin/Debug/net10.0", null, out _ ).ShouldNotBeNull();
        var keys = new Dictionary<string, IReadOnlyList<(string, string)>> { { "$Backs", [("AppIdentity:Local:Port", "test")] } };
        app.WriteDeploymentManifests( TestHelper.Monitor, production, keys ).ShouldBeTrue();

        var m = System.Text.Json.Nodes.JsonNode.Parse( File.ReadAllText( root.Combine( "Backs.Host/$StObjGen/Deployment.manifest" ) ) )!;
        m["FullName"]!.GetValue<string>().ShouldBe( "Sample/$Backs-{Name}/#Production" );
        m["Deployment"]!.GetValue<string>().ShouldBe( "#Production" );
        m["Publish"]!["PublishSingleFile"]!.GetValue<string>().ShouldBe( "true" );
        m["Secrets"]!.AsArray().Select( s => s!.GetValue<string>() ).ShouldBe( ["Backs:{Name}:Key", "Db"] );
        // An optional secret also required is required.
        m["OptionalSecrets"]!.AsArray().Select( s => s!.GetValue<string>() ).ShouldBe( ["Enlist:{Name}"] );
        m["PerDeployment"]!["AppIdentity:Local:Port"]!.GetValue<string>().ShouldBe( "tcp:0.0.0.0:{38000+Index}" );
        var configured = m["Instances"]!["Configured"]!.AsArray();
        configured.Count.ShouldBe( 2 );
        configured[1]!["Name"]!.GetValue<string>().ShouldBe( "2" );
        configured[1]!["Index"]!.GetValue<int>().ShouldBe( 2 );
        configured[1]!["FullName"]!.GetValue<string>().ShouldBe( "Sample/$Backs-2/#Production" );
        configured[1]!["Arguments"]![0]!.GetValue<string>().ShouldBe( "--Instance=2" );
        configured[1]!["Secrets"]!.AsArray().Select( s => s!.GetValue<string>() ).ShouldBe( ["Backs:2:Key", "Db"] );
        configured[1]!["OptionalSecrets"]!.AsArray().Select( s => s!.GetValue<string>() ).ShouldBe( ["Enlist:2"] );
        configured[1]!["PerDeployment"]!["AppIdentity:Local:Port"]!.GetValue<string>().ShouldBe( "tcp:0.0.0.0:38002" );
        m["Instances"]!["Dynamic"]!["From"]!.GetValue<int>().ShouldBe( 3 );
        m["Instances"]!["Dynamic"]!["To"]!.GetValue<int>().ShouldBe( 4 );

        // The same facts in the "architecture.md" of the host: the secrets by their names only.
        var (title, markdown) = app.Apps[0].Architecture.ShouldHaveSingleItem();
        title.ShouldBe( "The deployment" );
        markdown.ShouldContain( "- Deployment: `#Production` (environment `#Production`)" );
        markdown.ShouldContain( "`PublishSingleFile=true`" );
        markdown.ShouldContain( "- Secrets: `Backs:{Name}:Key`, `Db`" );
        markdown.ShouldContain( "- Optional secrets: `Enlist:{Name}`" );
        markdown.ShouldContain( "| AppIdentity:Local:Port | `tcp:0.0.0.0:{38000+Index}` |" );
        markdown.ShouldContain( "- `2`: `Sample/$Backs-2/#Production`" );
        markdown.ShouldContain( "- Dynamic: from 3 to 4" );
    }

    // What the AppIdentity contributor claims.
    sealed class IdentityContributor : IAppBuilderContributor
    {
        public bool Contribute( IActivityMonitor monitor, AppBuilderContext context ) => true;

        public bool ProjectFromCentral( IActivityMonitor monitor, CentralProjectionContext context )
        {
            context.ClaimKey( "Domain" );
            context.ClaimKey( "Environment" );
            return true;
        }
    }

    [Test]
    public void the_builder_of_a_deployment_is_projected_on_the_original_App()
    {
        var central = Create( _twoAppContexts, ("#Production", """{ "AppContexts": { "Front": { "App": { "Demo": 1 } } } }""") );
        var production = Load( central ).Single();
        var folder = central.RootFolder.Combine( "Deployment/.build/Production/Front.Builder" );
        Directory.CreateDirectory( folder );
        production.WriteBuilderProjection( TestHelper.Monitor, central, "Front", folder, [new IdentityContributor()] ).ShouldBeTrue();
        var text = File.ReadAllText( folder.AppendPart( "ckonf.jsonc" ) );
        text.ShouldStartWith( "// Generated from Deployment/#Production/ckonf.merged.json (the deployment '#Production'): do not edit." );
        var projected = System.Text.Json.Nodes.JsonNode.Parse( text, documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip } )!;
        projected["App"]!["AppProject"]!.GetValue<string>().ShouldBe( "../../../../Front/Other/Front.App" );
        projected["App"]!["HostProject"]!.GetValue<string>().ShouldBe( "../Front.Host", "The copy of the original host, next to the generated Builder." );
        projected["App"]!["Demo"]!.GetValue<int>().ShouldBe( 1 );

        production.WriteBuilderFile( folder, "Front" );
        CentralDeployment.TryReadBuilderFile( TestHelper.Monitor, folder, out var name, out var appContext ).ShouldBeTrue();
        name.ShouldBe( "#Production" );
        appContext.ShouldBe( "Front" );

        production.WriteBuilderProjection( TestHelper.Monitor, central, "Nope", folder, [new IdentityContributor()] ).ShouldBeFalse();
    }

    [Test]
    public void the_automatic_name_of_a_secret_starts_with_the_environment_and_the_domain_of_the_deployment()
    {
        const string json = """
            {
              "Domain": "Sample/Auth3",
              "AppContexts": { "Front": { "RootPath": "Front", "App": { "Demo": { "Password": { "$SECRET": "(auto)" } } } } }
            }
            """;
        var central = Create( json, ("#Production", "{}"), ("Paris/Shop/#Staging", "{}") );
        foreach( var (d, expected) in new[] { ("#Production", "Production:Sample:Auth3:Front:App:Demo:Password"),
                                              ("Paris/Shop/#Staging", "Staging:Paris:Shop:Front:App:Demo:Password") } )
        {
            var deployment = Load( central ).Single( x => x.Name == d );
            var folder = central.RootFolder.Combine( $"Deployment/.build/{deployment.AssetName}/Front.Builder" );
            Directory.CreateDirectory( folder );
            deployment.WriteBuilderProjection( TestHelper.Monitor, central, "Front", folder, [new IdentityContributor()] ).ShouldBeTrue();
            var text = File.ReadAllText( folder.AppendPart( "ckonf.jsonc" ) );
            var projected = ImmutableConfigurationSection.CreateFromJson( "ckonf", text[text.IndexOf( '{' )..] );
            projected["App:Demo:Password:$SECRET"].ShouldBe( expected );
        }
    }

    [Test]
    public void an_App_to_which_the_deployment_adds_packages_is_projected_on_its_wrapper()
    {
        var central = Create( _twoAppContexts, ("#Production", """{ "Deployment": { "Apps": { "$Front": { "Packages": [ "Some.Extension" ] } } } }""") );
        var production = Load( central ).Single();
        var folder = central.RootFolder.Combine( "Deployment/.build/Production/Front.Builder" );
        Directory.CreateDirectory( folder );
        var front = central.AllApps.Single( a => a.Name == "$Front" );
        var auth3 = central.AllApps.Single( a => a.Name == "$Auth3" );
        production.GetAppProjectFolder( folder, front ).ShouldBe( central.RootFolder.Combine( "Deployment/.build/Production/Front.App" ),
                                                                   "Next to the generated Builder, named like the original." );
        production.GetAppProjectFolder( folder, auth3 ).ShouldBe( auth3.AppProjectFolder, "No added package: the original project." );
        production.WriteBuilderProjection( TestHelper.Monitor, central, "Front", folder, [new IdentityContributor()] ).ShouldBeTrue();
        var projected = System.Text.Json.Nodes.JsonNode.Parse( File.ReadAllText( folder.AppendPart( "ckonf.jsonc" ) ),
                                                               documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip } )!;
        projected["App"]!["AppProject"]!.GetValue<string>().ShouldBe( "../Front.App" );
    }
}
