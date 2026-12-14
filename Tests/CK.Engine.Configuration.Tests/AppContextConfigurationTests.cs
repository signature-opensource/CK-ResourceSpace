using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppBuilder.Tests;

[TestFixture]
public class AppContextConfigurationTests
{
    // A solution folder with a "Backs.Builder" project and the .App/.Host projects of the given Apps.
    static NormalizedPath CreateSolution( string ckonf, params string[] apps )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        File.WriteAllText( root.AppendPart( "Sample.slnx" ), "<Solution />" );
        var builder = root.AppendPart( "Backs.Builder" );
        Directory.CreateDirectory( builder );
        File.WriteAllText( builder.AppendPart( "ckonf.jsonc" ), ckonf );
        foreach( var a in apps )
        {
            Directory.CreateDirectory( root.AppendPart( $"{a}.App" ) );
            Directory.CreateDirectory( root.AppendPart( $"{a}.Host" ) );
        }
        return builder;
    }

    static AppContextConfiguration? Load( NormalizedPath builder, out EngineConfiguration? engine, XElement? ckSetup = null )
        => AppContextConfiguration.Load( TestHelper.Monitor, builder, "bin/Debug/net10.0", ckSetup, out engine );

    [Test]
    public void the_Apps_are_named_and_their_projects_follow_the_convention()
    {
        var builder = CreateSolution( """
            {
              // Comments are allowed.
              "Apps": {
                "$Back2": {
                  "CompileOption": "Parse",
                  "Types": [ "CK.Core.IActivityMonitor, CK.ActivityMonitor", "CK.Core.IParallelLogger, CK.ActivityMonitor" ],
                  "AppIdentity": { "FullName": "Sample/$Back2" }
                },
                "$Back1": { "AppIdentity": { "FullName": "Sample/$Back1" } }
              }
            }
            """, "Back1", "Back2" );
        var root = builder.RemoveLastPart();
        var app = Load( builder, out var engine ).ShouldNotBeNull();
        engine.ShouldNotBeNull();

        // Sorted by name: their order in the file means nothing. An App is a BinPath of the engine.
        app.Apps.Select( a => a.Name ).ShouldBe( ["$Back1", "$Back2"] );
        engine.BinPaths.Select( b => b.Name ).ShouldBe( ["Back1", "Back2"] );
        engine.FirstBinPath.Name.ShouldBe( "Back1" );

        var back2 = app.Apps[1];
        back2.AppProjectPath.ShouldBe( root.AppendPart( "Back2.App" ) );
        back2.HostProjectPath.ShouldBe( root.AppendPart( "Back2.Host" ) );
        back2.BinPathConfiguration.Path.ShouldBe( root.AppendPart( "Back2.App" ).Combine( "bin/Debug/net10.0" ) );
        back2.BinPathConfiguration.ProjectPath.ShouldBe( root.AppendPart( "Back2.Host" ) );
        back2.BinPathConfiguration.CompileOption.ShouldBe( CompileOption.Parse );
        // An App always discovers its folder: single types without a package add to the playground.
        back2.BinPathConfiguration.DiscoverAssembliesFromPath.ShouldBeTrue();
        back2.BinPathConfiguration.Assemblies.ShouldBeEmpty();
        app.Apps[0].BinPathConfiguration.DiscoverAssembliesFromPath.ShouldBeTrue();
        // The kind of a type is never configured: a single type only ensures that it is registered.
        back2.BinPathConfiguration.Types.Select( t => (t.Type, t.Kind) )
             .ShouldBe( [(typeof( IActivityMonitor ), ConfigurableAutoServiceKind.None), (typeof( IParallelLogger ), ConfigurableAutoServiceKind.None)],
                        ignoreOrder: true );
        back2.Configuration["AppIdentity:FullName"].ShouldBe( "Sample/$Back2" );

        // The architecture writes the single types on one line.
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        app.WriteArchitecture( TestHelper.Monitor ).ShouldBeTrue();
        File.ReadAllText( back2.HostProjectPath.AppendPart( AppContextConfiguration.ArchitectureFileName ) )
            .ShouldContain( "- Types: `CK.Core.IActivityMonitor, CK.ActivityMonitor`, `CK.Core.IParallelLogger, CK.ActivityMonitor`" );
    }

    [Test]
    public void the_hosts_appsettings_are_projections_without_the_compile_keys()
    {
        var builder = CreateSolution( """
            {
              "App": {
                  "Name": "$Front",
                  "Types": [ "CK.Core.IActivityMonitor, CK.ActivityMonitor" ],
                  "AppIdentity": { "FullName": "Sample/$Front" },
                  "Local": { "PartyClient": { "App": { "Type": "TypeScript", "Kind": "DefaultApp", "StaticFiles": { "AssetsMaxAge": "01:00:00" } } } },
                  "ConnectionStrings": { "Db": "Server=.;Database=Sample;Trust='yes'" }
              }
            }
            """, "Front" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var front = app.Apps.Single();
        // A contributor declares the compile time keys of the sections it handles.
        front.AddCompileKey( "Local:PartyClient:App:Type" );
        front.AddCompileKey( "Local:PartyClient:App:Kind" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();

        var file = front.HostProjectPath.AppendPart( "appsettings.json" );
        var text = File.ReadAllText( file );
        text.ShouldStartWith( "// Generated from Backs.Builder/ckonf.jsonc: do not edit." );
        text.ShouldNotContain( "Types" );
        text.ShouldNotContain( "\"Name\"" );
        text.ShouldNotContain( "\"Type\"" );
        text.ShouldNotContain( "DefaultApp" );
        text.ShouldContain( "\"AssetsMaxAge\": \"01:00:00\"" );
        // No escaping of the quotes in the values.
        text.ShouldContain( "Trust='yes'" );
        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", text );
        projected["AppIdentity:FullName"].ShouldBe( "Sample/$Front" );

        // Unchanged: not written again.
        var written = File.GetLastWriteTimeUtc( file );
        System.Threading.Thread.Sleep( 50 );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        File.GetLastWriteTimeUtc( file ).ShouldBe( written );
    }

    [Test]
    public void the_AppIdentity_section_is_projected_as_written()
    {
        var builder = CreateSolution( """
            {
              "App": {
                  "Name": "$Back",
                  "Logging": { "LogLevel": { "Default": "Warning" } },
                  "AppIdentity": {
                    "FullName": "Sample/$Back",
                    "Local": { "HttpEndpoint": true },
                    "Remotes": { "Front": { "DomainName": "Sample" } }
                  }
              }
            }
            """, "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps.Single();
        // One path: the keys of the App are the keys of its host.
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();

        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected.GetChildren().Select( c => c.Key ).ShouldBe( ["Logging", "AppIdentity"] );
        projected["AppIdentity:FullName"].ShouldBe( "Sample/$Back" );
        projected["AppIdentity:Local:HttpEndpoint"].ShouldBe( "True" );
        projected["AppIdentity:Remotes:Front:DomainName"].ShouldBe( "Sample" );
        projected["Logging:LogLevel:Default"].ShouldBe( "Warning" );
    }

    [Test]
    public void a_declaration_emptied_by_the_projection_is_written_true()
    {
        var builder = CreateSolution( """
            {
              "App": {
                  "Name": "$Back",
                  "Local": { "PartyClient": { "App": { "NgApp": { "Barrels": [ "a" ] }, "Hosting": { "DevServerPort": 4200, "UseDist": true }, "Other": { "Port": 1 } } } }
              }
            }
            """, "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps.Single();
        back.AddCompileKey( "Local:PartyClient:App:NgApp:Barrels" );
        back.AddCompileKey( "Local:PartyClient:App:Hosting:DevServerPort" );
        back.AddCompileKey( "Local:PartyClient:App:Other:Port" );
        back.AddDeclarationKey( "Local:PartyClient:App:NgApp" );
        back.AddDeclarationKey( "Local:PartyClient:App:Hosting" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();

        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected["Local:PartyClient:App:NgApp"].ShouldBe( "True", "Emptied: the declaration stays." );
        projected["Local:PartyClient:App:Hosting:UseDist"].ShouldBe( "True", "Not emptied: the section stays." );
        projected["Local:PartyClient:App:Other"].ShouldBeNull( "Not a declaration: an emptied section disappears." );
    }

    [Test]
    public void the_values_projected_by_a_contributor_are_root_sections_of_the_host()
    {
        var builder = CreateSolution( """{ "App": { "Name": "$Back", "AppIdentity": { "FullName": "Sample/$Back" }, "Logging": { "LogLevel": { "Default": "Warning" } } } }""", "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps.Single();
        back.ProjectValue( "Sample:ConnectionString", "Server=.;Database=Db" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();

        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected.GetChildren().Select( c => c.Key ).ShouldBe( ["AppIdentity", "Logging", "Sample"] );
        projected["Sample:ConnectionString"].ShouldBe( "Server=.;Database=Db" );
    }

    [Test]
    public void a_projected_value_cannot_be_in_a_key_of_the_App()
    {
        var builder = CreateSolution( """{ "App": { "Name": "$Back", "Sample": {} } }""", "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        app.Apps[0].ProjectValue( "Sample:ConnectionString", "Server=.;Database=Db" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.WriteProjections( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "is the root section in which 'Sample:ConnectionString' is projected" ) );
        }
    }

    [Test]
    public void the_compile_keys_are_never_projected_the_architecture_describes_the_App()
    {
        var builder = CreateSolution( """
            {
              "App": { "Name": "$Front", "Types": [], "Local": { "Kind": "DefaultApp", "Size": 3 } }
            }
            """, "Front" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        app.Apps[0].AddCompileKey( "Local:Kind" );
        // A section that starts with new lines (an empty first part) has no extra blank line.
        app.Apps[0].AddArchitecture( "The party", "\n\nIts kind is `DefaultApp`." );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        app.WriteArchitecture( TestHelper.Monitor ).ShouldBeTrue();
        var host = app.Apps[0].HostProjectPath;
        var settings = File.ReadAllText( host.AppendPart( "appsettings.json" ) );
        settings.ShouldNotContain( "DefaultApp" );
        settings.ShouldNotContain( "Types" );
        settings.ShouldContain( "\"Size\": 3" );
        var architecture = File.ReadAllText( host.AppendPart( AppContextConfiguration.ArchitectureFileName ) ).ReplaceLineEndings( "\n" );
        architecture.ShouldStartWith( "<!-- Generated from Backs.Builder/ckonf.jsonc: do not edit. -->\n# The App '$Front'" );
        architecture.ShouldContain( "## The type set\n\nThe types of the Model packages that the App project references (its heads and what they bring).\n\n- Types: *(none)*\n" );
        architecture.ShouldContain( "## The party\n\nIts kind is `DefaultApp`.\n" );
    }

    [Test]
    public void the_App_is_the_party_of_the_AppContext_by_default()
    {
        var builder = CreateSolution( """{ "App": { "AppIdentity": { "FullName": "Sample/$Backs" } } }""", "Backs" );
        var app = Load( builder, out var engine ).ShouldNotBeNull();
        app.Apps.Single().Name.ShouldBe( "$Backs" );
        engine.ShouldNotBeNull().FirstBinPath.Name.ShouldBe( "Backs", "The BinPath is named after the .App project." );
    }

    [Test]
    public void AppProject_and_HostProject_depart_from_the_convention()
    {
        var builder = CreateSolution( """
            { "App": { "Name": "$Back", "AppProject": "../Other/Back.App", "HostProject": "../Back.Host" } }
            """, "Back" );
        var root = builder.RemoveLastPart();
        Directory.CreateDirectory( root.Combine( "Other/Back.App" ) );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        app.Apps[0].AppProjectPath.ShouldBe( root.Combine( "Other/Back.App" ) );
    }

    [TestCase( """{ "App": { "Name": "$Back", "HostProject": "../../Outside.Host" } }""", "leaves the solution's folder" )]
    [TestCase( """{ "App": { "Name": "$Missing" } }""", "doesn't exist (by convention: 'Missing.App'" )]
    [TestCase( """{ "App": {} }""", "doesn't exist (by convention: 'Backs.App'" )]
    [TestCase( """{ "Apps": { "$Back": {}, "$back": {} } }""", "Duplicate key 'Apps:$back'" )]
    [TestCase( """{ "Apps": { "$Back": {}, "$Other": 1 } }""", "\"ckonf:Apps:$Other\" in" )]
    [TestCase( """{ "Apps": { "Back": {} } }""", "Invalid App name 'Back'" )]
    [TestCase( """{ "Apps": { "$Back": { "Name": "$Back" } } }""", "it has no \"Name\"" )]
    [TestCase( """{ "Apps": [ {} ] }""", "must be an object: the Apps keyed by their name" )]
    [TestCase( """{ "Apps": {} }""", "at least one" )]
    [TestCase( """{ }""", "must define its App" )]
    [TestCase( """{ "App": { "Name": "$Back" }, "Apps": { "$Back": {} } }""", "not both" )]
    [TestCase( """{ "App": { "Name": "" } }""", "the name of an App is its party name" )]
    [TestCase( """{ "App": { "Name": "Back" } }""", "the name of an App is its party name" )]
    [TestCase( """{ "App": { "Name": "$Back", "name": "Back" } }""", "Duplicate key 'App:name'" )]
    [TestCase( """{ "Other": 1, "App": { "Name": "$Back" } }""", "Invalid \"Other\" in" )]
    [TestCase( """{ "App": { "Name": "$Back", "DiscoverAssembliesFromPath": true } }""", "The App '$Back' has \"DiscoverAssembliesFromPath\": an App has no such key" )]
    [TestCase( """{ "App": { "Name": "$Back", "Assemblies": [ "A" ], "discoverAssembliesFromPath": false } }""", "The App '$Back' has \"Assemblies\" and \"discoverAssembliesFromPath\"" )]
    public void invalid_configurations_are_errors( string ckonf, string expected )
    {
        var builder = CreateSolution( ckonf, "Back" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder, out var engine ).ShouldBeNull();
            engine.ShouldBeNull();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void the_configurable_singletons_are_root_keys_of_the_App_and_of_its_host()
    {
        var builder = CreateSolution( """
            {
              "App": {
                  "Name": "$Back",
                  "AppIdentity": { "FullName": "Sample/$Back" },
                  "CrisExecutionHost": { "ParallelRunnerCount": 4 },
                  "Globalization": { "ActiveCultures": "fr, en", "Other": 1 },
                  "$LOCK": { "CrisExecutionHost:ParallelRunnerCount": "Compile" },
                  "Logging": { "LogLevel": { "Default": "Warning" } }
              }
            }
            """, "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps.Single();
        // What the builder does for the configurable singletons of the App: it declares their keys, and the Compile
        // values of their model are compile keys. A key of a singleton has the same path in the App and in its host.
        back.DeclareConfigurableTypeKey( "AppIdentity" );
        back.DeclareConfigurableTypeKey( "CrisExecutionHost" );
        back.DeclareConfigurableTypeKey( "Globalization" );
        back.AddCompileValue( "Globalization:ActiveCultures" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        app.WriteArchitecture( TestHelper.Monitor ).ShouldBeTrue();

        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) ) );
        projected.GetChildren().Select( c => c.Key ).ShouldBe( ["AppIdentity", "CrisExecutionHost", "Globalization", "Logging"] );
        projected["CrisExecutionHost:ParallelRunnerCount"].ShouldBe( "4" );
        projected["Globalization:ActiveCultures"].ShouldBeNull( "A Compile value is not projected." );
        projected["Globalization:Other"].ShouldBe( "1" );
        // The "$LOCK" are removed from the configuration of the AppContext that the engine receives.
        app.Configuration.Path.ShouldBe( "ckonf" );
        app.Configuration["App:CrisExecutionHost:ParallelRunnerCount"].ShouldBe( "4" );
        app.Configuration.TryGetSection( "App:$LOCK" ).ShouldBeNull();

        // The root keys that nothing of the App owns are the ones of the host: projected as they are, and listed.
        var architecture = File.ReadAllText( back.HostProjectPath.AppendPart( AppContextConfiguration.ArchitectureFileName ) );
        architecture.ShouldContain( "## The other root keys" );
        architecture.ShouldContain( "`Logging`" );
        architecture.ShouldNotContain( "`Globalization`" );
        architecture.ShouldNotContain( "`AppIdentity`" );
        architecture.ShouldNotContain( "`Name`" );
    }

    [Test]
    public void a_section_of_a_configurable_type_that_says_nothing_is_not_projected()
    {
        var builder = CreateSolution( """
            {
              "App": {
                  "Name": "$Back",
                  "Emptied": { "Culture": "fr", "Nested": { "Burnt": 1 } },
                  "Kept": { "Culture": "fr", "Nested": { "Burnt": 1 }, "Items": [ { "Burnt": 1 } ], "Other": {} },
                  "Empty": {},
                  "Defaults": true,
                  "HostSection": {}
              }
            }
            """, "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps.Single();
        foreach( var name in new[] { "Emptied", "Kept", "Empty", "Defaults", "Absent" } ) back.DeclareConfigurableTypeKey( name );
        back.AddCompileValue( "Emptied:Culture" );
        back.AddCompileValue( "Emptied:Nested:Burnt" );
        back.AddCompileValue( "Kept:Nested:Burnt" );
        back.AddCompileValue( "Kept:Items:0:Burnt" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();

        var text = File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) );
        var projected = ImmutableConfigurationSection.CreateFromJson( "appsettings", text );
        // A configurable type has no activation: its section is not written when it is empty, true, or emptied by the
        // values that the build burns. What the host reads is its own business.
        projected.GetChildren().Select( c => c.Key ).ShouldBe( ["Kept", "HostSection"] );
        // An object that the removal empties is removed with it; an item of an array and an empty object of the
        // configuration are kept.
        projected.GetRequiredSection( "Kept" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Culture", "Items", "Other"] );
        text.ShouldNotContain( "Burnt" );
    }

    [Test]
    public void a_configurable_type_and_a_projected_value_can_not_share_a_name()
    {
        var builder = CreateSolution( """{ "App": { "Name": "$Back" } }""", "Back" );
        var app = Load( builder, out _ ).ShouldNotBeNull();
        var back = app.Apps[0];
        back.DeclareConfigurableTypeKey( "Sample" );
        back.ProjectValue( "sample:ConnectionString", "Server=.;Database=Db" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.WriteProjections( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "is the section of a configurable type of the App: a name has one owner." ) );
        }
    }

    [Test]
    public void an_App_finds_its_section_by_its_BinPath()
    {
        var builder = CreateSolution( """
            {
              "Apps": {
                "$Back2": { "AppIdentity": { "FullName": "Sample/$Back2" } },
                "$Back1": { "AppProject": "../Other/Renamed.App", "AppIdentity": { "FullName": "Sample/$Back1" } }
              }
            }
            """, "Back1", "Back2" );
        Directory.CreateDirectory( builder.RemoveLastPart().Combine( "Other/Renamed.App" ) );
        var app = Load( builder, out var engine ).ShouldNotBeNull();
        engine.ShouldNotBeNull().BinPaths.Select( b => b.Name ).ShouldBe( ["Renamed", "Back2"] );
        foreach( var a in app.Apps )
        {
            var found = AppContextConfiguration.FindAppSection( app.Configuration, a.BinPathConfiguration.Name ).ShouldNotBeNull();
            found.Path.ShouldBe( a.Configuration.Path );
            found["AppIdentity:FullName"].ShouldBe( $"Sample/{a.Name}" );
        }
        AppContextConfiguration.FindAppSection( app.Configuration, "Back1" ).ShouldBeNull( "Its .App project is 'Renamed.App'." );
        AppContextConfiguration.GetBinPathName( "Customers.$Acme", null ).ShouldBe( "Customers.Acme" );

        // The single App of an AppContext is its "App".
        var single = ImmutableConfigurationSection.CreateFromJson( "ckonf", """{ "App": { "AppIdentity": { "FullName": "Sample/$Back" } } }""" );
        AppContextConfiguration.FindAppSection( single, "Whatever" ).ShouldNotBeNull()["AppIdentity:FullName"].ShouldBe( "Sample/$Back" );
    }

    [Test]
    public void the_CKSetup_xml_brings_the_root_but_no_BinPath()
    {
        var builder = CreateSolution( """{ "App": { "Name": "$Back" } }""", "Back" );
        var withRoot = XElement.Parse( "<Setup><TraceDependencySorterInput>true</TraceDependencySorterInput></Setup>" );
        Load( builder, out var engine, withRoot ).ShouldNotBeNull();
        engine.ShouldNotBeNull().TraceDependencySorterInput.ShouldBeTrue();

        var withBinPaths = XElement.Parse( "<Setup><BinPaths><BinPath Path=\"../Back.App/bin/Debug/net10.0\" /></BinPaths></Setup>" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder, out _, withBinPaths ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( "defines BinPaths" ) );
        }
    }

    [Test]
    public void the_packages_of_an_App_are_its_references_its_Types_has_single_types_only()
    {
        var builder = CreateSolution( """
            {
              "Apps": {
                "$Back1": { "Types": [ "CK.Core.IActivityMonitor, CK.ActivityMonitor" ], "ExcludedTypes": [ "*, CK.DB.Zone" ] }
              }
            }
            """, "Back1" );
        Load( builder, out var engine ).ShouldNotBeNull();
        var back1 = engine.ShouldNotBeNull().FindBinPath( "Back1" ).ShouldNotBeNull();
        // The engine discovers the folder of the App: its references are its packages.
        back1.DiscoverAssembliesFromPath.ShouldBeTrue();
        back1.Packages.ShouldBeEmpty();
        back1.ExcludedPackages.ShouldBe( ["CK.DB.Zone"] );
        back1.Types.Select( t => t.Type ).ShouldBe( [typeof( IActivityMonitor )] );
    }

    [TestCase( "*, CK.IO.Actor", "Invalid \"ckonf:App:Types:0\": '*, CK.IO.Actor' is a package. The packages of an App are the references of its App project (its PackageReference 'CK.IO.Actor')" )]
    [TestCase( "CK.IO.*, CK.IO.Actor", "a pattern selects a package only" )]
    public void a_package_or_a_pattern_in_the_Types_of_an_App_is_an_error( string entry, string message )
    {
        var builder = CreateSolution( $$"""{ "App": { "Name": "$Back", "Types": [ "{{entry}}" ] } }""", "Back" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder, out var engine ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( message ), $"Expected: {message}" );
        }
    }

    [Test]
    public void the_kind_of_a_type_is_not_configured()
    {
        // The kind of an external type is declared by an adapter package ([assembly: AddType( typeof( X ), kind )]).
        var builder = CreateSolution( """
            { "App": { "Name": "$Back", "Types": [ { "Name": "CK.Core.IParallelLogger, CK.ActivityMonitor", "Kind": "IsScoped" } ] } }
            """, "Back" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Load( builder, out var engine ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( "Invalid \"ckonf:App:Types:0\": a type is its assembly qualified name. The kind of an external type is declared by an adapter package" ) );
        }
    }
}
