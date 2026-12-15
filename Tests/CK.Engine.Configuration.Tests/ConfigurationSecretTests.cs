using CK.Core;
using CK.Packaging.Abstractions;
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
public class ConfigurationSecretTests
{
    static AppContextConfiguration Load( string ckonf )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        File.WriteAllText( root.AppendPart( "Sample.slnx" ), "<Solution />" );
        var builder = root.AppendPart( "Backs.Builder" );
        Directory.CreateDirectory( builder );
        File.WriteAllText( builder.AppendPart( "ckonf.jsonc" ), ckonf );
        Directory.CreateDirectory( root.AppendPart( "Backs.App" ) );
        Directory.CreateDirectory( root.AppendPart( "Backs.Host" ) );
        return AppContextConfiguration.Load( TestHelper.Monitor, builder, "bin/Debug/net10.0", null, out _ ).ShouldNotBeNull();
    }

    // What the AppIdentity contributor declares: the "AppIdentity" singleton is read at start, the local party is an
    // anchor whose values may come from the "Defaults".
    static void DeclareParty( AppConfiguration a )
    {
        a.DeclareInitSection( "AppIdentity" );
        a.DeclareSectionKinds( "AppIdentity:Local", ["Party"], ["AppIdentity:Defaults"] );
    }

    static BuildSecrets Secrets( params (string Name, string Value)[] secrets )
        => BuildSecrets.ForDevelopment( secrets.ToDictionary( s => s.Name, s => s.Value, StringComparer.OrdinalIgnoreCase ) );

    [Test]
    public void a_handle_is_projected_as_is_and_a_Compile_lock_burns_the_value_of_its_secret()
    {
        var app = Load( """
            {
              "App": {
                "AppIdentity": {
                  "FullName": "Sample/$Back",
                  "Local": { "Oidc": { "Duende": { "ClientSecret": { "$SECRET": "Duende:ClientSecret" } },
                                       "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret" } } } }
                },
                "$LOCK": { "AppIdentity:Local:Oidc:Google:ClientSecret": "Compile" }
              }
            }
            """ );
        var back = app.Apps.Single();
        DeclareParty( back );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ApplyLocks( TestHelper.Monitor, secrets: Secrets( ("Google:ClientSecret", "g00gle") ) ).ShouldBeTrue();
            texts.ShouldContain( t => t.Contains( "the value of the secret 'Google:ClientSecret' is burnt in the binary" ) );
        }
        app.CheckSecrets( TestHelper.Monitor ).ShouldBeTrue();

        back.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        back.BinPathConfiguration.CompiledValues["AppIdentity:Local:Oidc:Google:ClientSecret"].ShouldBe( "g00gle" );
        back.BurntHandles.ShouldBe( ["AppIdentity:Local:Oidc:Google:ClientSecret:$SECRET"] );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var text = File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldContain( "\"$SECRET\": \"Duende:ClientSecret\"" );
        text.ShouldNotContain( "Google:ClientSecret" );
        text.ShouldNotContain( "g00gle" );
    }

    [Test]
    public void a_missing_optional_secret_of_the_Compile_level_is_absent_a_missing_required_one_is_an_error()
    {
        const string ckonf = """
            {
              "App": {
                "AppIdentity": {
                  "FullName": "Sample/$Back",
                  "Local": { "Ticket": { "$SECRET?": "Enlist:Back" }, "Key": { "$SECRET": "Back:Key" } }
                },
                "$LOCK": { "AppIdentity:Local:Ticket": "Compile", "AppIdentity:Local:Key": "Compile" }
              }
            }
            """;
        var app = Load( ckonf );
        var back = app.Apps.Single();
        DeclareParty( back );
        app.ApplyLocks( TestHelper.Monitor, secrets: Secrets( ("Back:Key", "k") ) ).ShouldBeTrue();
        app.CheckSecrets( TestHelper.Monitor ).ShouldBeTrue();
        back.BinPathConfiguration.CompiledValues.ContainsKey( "AppIdentity:Local:Ticket" ).ShouldBeFalse();
        back.BinPathConfiguration.CompiledValues["AppIdentity:Local:Key"].ShouldBe( "k" );
        back.BurntHandles.ShouldBe( ["AppIdentity:Local:Key:$SECRET", "AppIdentity:Local:Ticket:$SECRET?"], ignoreOrder: true );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) ).ShouldNotContain( "Enlist:Back" );

        var missing = Load( ckonf );
        DeclareParty( missing.Apps.Single() );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            missing.ApplyLocks( TestHelper.Monitor, secrets: Secrets() ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "\"AppIdentity:Local:Key\" is a secret of the Compile level: its value is burnt in the binary, but the secret 'Back:Key' is missing from \"#Dev/Secrets.json\"." ) );
        }
    }

    [Test]
    public void a_secret_of_the_Compile_level_with_the_placeholders_of_a_fleet_is_an_error()
    {
        var app = Load( """
            {
              "App": { "InstanceCount": 2,
                       "AppIdentity": { "FullName": "Sample/$Back-{Name}", "Local": { "Key": { "$SECRET": "Back:{Name}:Key" } } },
                       "$LOCK": { "AppIdentity:Local:Key": "Compile" } }
            }
            """ );
        DeclareParty( app.Apps.Single() );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ApplyLocks( TestHelper.Monitor, secrets: Secrets( ("Back:1:Key", "k") ) ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "its name 'Back:{Name}:Key' uses the placeholders of the instances of a fleet" ) );
        }
    }

    [Test]
    public void the_build_of_a_deployment_reads_the_folder_of_secrets()
    {
        NormalizedPath folder = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( folder );
        File.WriteAllText( folder.AppendPart( "Back__Key" ), "k3y\n" );
        File.WriteAllText( folder.AppendPart( "..data" ), "ignored" );
        var app = Load( """{ "App": { "AppIdentity": { "FullName": "Sample/$Back" } } }""" );
        // A solution with its "#Production" deployment.
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        var production = root.AppendPart( CentralDeployment.FolderName ).AppendPart( "#Production" );
        Directory.CreateDirectory( production );
        File.WriteAllText( production.AppendPart( CKonfFile.FileName ), "{}" );
        const string centralText = """{ "Domain": "Sample/Auth3", "AppContexts": { "Back": { "RootPath": "Back", "App": {} } } }""";
        File.WriteAllText( root.AppendPart( CKonfFile.FileName ), centralText );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( CKonfFile.FileName ), centralText ).ShouldNotBeNull();
        CentralDeployment.TryLoad( TestHelper.Monitor, central, out var deployments ).ShouldBeTrue();
        var deployment = deployments.ShouldHaveSingleItem();

        BuildSecrets.TryLoad( TestHelper.Monitor, app, deployment, v => v == BuildSecrets.DirectoryVariable ? folder.Path : null, out var secrets ).ShouldBeTrue();
        bool success = true;
        secrets.TryResolve( TestHelper.Monitor, "X", "back:key", false, null, out var value, ref success ).ShouldBeTrue();
        value.ShouldBe( "k3y" );
        // A deployment never uses a development default.
        secrets.TryResolve( TestHelper.Monitor, "X", "Back:Other", false, "dev", out _, ref success ).ShouldBeFalse();
        success.ShouldBeFalse();
        success = true;

        // Without the folder, a secret to burn is an error.
        BuildSecrets.TryLoad( TestHelper.Monitor, app, deployment, _ => null, out secrets ).ShouldBeTrue();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            secrets.TryResolve( TestHelper.Monitor, "X", "Back:Key", false, null, out _, ref success ).ShouldBeFalse();
            success.ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "the build of the deployment '#Production' has no folder of secrets (the CK_SECRETS_DIRECTORY environment variable names it)" ) );
        }
        // A missing folder is an error.
        BuildSecrets.TryLoad( TestHelper.Monitor, app, deployment, _ => folder.AppendPart( "Nope" ).Path, out _ ).ShouldBeFalse();
    }

    [Test]
    public void the_folder_of_secrets_has_a_file_per_secret()
    {
        NormalizedPath folder = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( folder );
        File.WriteAllText( folder.AppendPart( "Enlist__Worker2" ), "ticket\r\n" );
        File.WriteAllText( folder.AppendPart( "Db" ), "cs" );
        File.WriteAllText( folder.AppendPart( ".hidden" ), "x" );
        ConfigurationSecret.TryReadDirectory( folder, out var secrets, out var error ).ShouldBeTrue( error );
        secrets.Count.ShouldBe( 2 );
        secrets["enlist:worker2"].ShouldBe( "ticket" );
        secrets["Db"].ShouldBe( "cs" );
        File.WriteAllText( folder.AppendPart( "Empty" ), "" );
        ConfigurationSecret.TryReadDirectory( folder, out _, out error ).ShouldBeFalse();
        error.ShouldContain( "is empty" );
        ConfigurationSecret.TryReadDirectory( folder.AppendPart( "Nope" ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "doesn't exist" );
    }

    [Test]
    public void a_handle_of_a_real_object_is_burnt_by_its_lock_in_each_App()
    {
        var app = Load( """
            {
              "SqlServer": {
                "DefaultDatabaseConnectionString": { "$SECRET": "Db" },
                "$LOCK": { "DefaultDatabaseConnectionString": "Compile" }
              },
              "App": { "AppIdentity": { "FullName": "Sample/$Back" } }
            }
            """ );
        var back = app.Apps.Single();
        // What the builder does: the section is projected in the App that holds the real object, read at start.
        app.ProjectRealObjects( TestHelper.Monitor, a => new Dictionary<string, IReadOnlyCollection<string>> { { "SqlServer", ["DefaultDatabaseConnectionString"] } } )
           .ShouldBeTrue();
        back.DeclareInitSection( "SqlServer" );
        app.CheckSecrets( TestHelper.Monitor ).ShouldBeTrue();
        app.ApplyLocks( TestHelper.Monitor, secrets: Secrets( ("Db", "Server=.;Database=Db") ) ).ShouldBeTrue();
        // The value of the secret is burnt at the path of the value, the handle is neither burnt nor written.
        back.BinPathConfiguration.CompiledValues.ShouldHaveSingleItem().ShouldBe( new( "SqlServer:DefaultDatabaseConnectionString", "Server=.;Database=Db" ) );
        back.BurntHandles.ShouldBe( ["SqlServer:DefaultDatabaseConnectionString:$SECRET"] );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var text = File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldNotContain( "$SECRET" );
        text.ShouldNotContain( "Database=Db" );
    }

    [TestCase( """{ "$SECRET": "Bad Name" }""", "Invalid secret name" )]
    [TestCase( """{ "$SECRET": "A::B" }""", "Invalid secret name" )]
    [TestCase( """{ "$SECRET": { "Name": "A" } }""", "Invalid secret name" )]
    [TestCase( """{ "$SECRET": "A", "Other": 3 }""", "must be its only key" )]
    [TestCase( """{ "$SECRET": "Back:{Name}:Key" }""", "has a placeholder: only the handles of a fleet App" )]
    [TestCase( """{ "$SECRET?": "Bad Name" }""", "Invalid secret name" )]
    [TestCase( """{ "$SECRET?": "A", "Other": 3 }""", "\"$SECRET?\" must be its only key" )]
    [TestCase( """{ "$SECRET": "A", "$DEV_DEFAULT": "d", "Other": 3 }""", "must be its only key (with its optional \"$DEV_DEFAULT\")" )]
    [TestCase( """{ "$DEV_DEFAULT": "d" }""", "Local:Secret\" must be a handle ({ \"$SECRET\": \"<Name>\", \"$DEV_DEFAULT\": \"<value>\" })" )]
    [TestCase( """{ "$SECRET": "A", "$DEV_DEFAULT": { "X": "d" } }""", "is the development default of a secret handle: it is a value, not a section" )]
    [TestCase( """{ "$SECRET": "(auto)" }""", "is the automatic name: only the central configuration of a solution resolves it" )]
    [TestCase( """{ "$SECRET": "A", "$DEV_DEFAULT": "db-{Name}" }""", "has a placeholder: only the handles of a fleet App" )]
    public void an_invalid_handle_is_an_error( string handle, string message )
    {
        var app = Load( $$"""
            {
              "App": { "AppIdentity": { "FullName": "Sample/$Back", "Local": { "Secret": {{handle}} } } }
            }
            """ );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.CheckSecrets( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( message ) );
        }
    }

    [Test]
    public void a_development_default_is_used_by_the_development_build_only_and_never_projected_for_a_deployment()
    {
        const string ckonf = """
            {
              "App": {
                "AppIdentity": {
                  "FullName": "Sample/$Back",
                  "Local": { "Oidc": { "Duende": { "ClientSecret": { "$SECRET": "Duende:ClientSecret", "$DEV_DEFAULT": "secret" } },
                                       "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret", "$DEV_DEFAULT": "g00gle-test" } } },
                             "Ticket": { "$SECRET?": "Enlist:Back", "$DEV_DEFAULT": "t" } }
                },
                "$LOCK": { "AppIdentity:Local:Oidc:Google:ClientSecret": "Compile" }
              }
            }
            """;
        var app = Load( ckonf );
        var back = app.Apps.Single();
        DeclareParty( back );
        var declared = new PackageConfigurationSecret( "AuthCenterOidcFeatureDriver", ["Oidc"], "Party:*:ClientSecret" );
        // A handle with its development default is valid and is not a plain value (nothing reported).
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeTrue();
            texts.ShouldNotContain( t => t.Contains( "is a secret" ) );
        }
        // The development build: no "#Dev/Secrets.json" (the secret is missing), the development default is burnt with an info.
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.ApplyLocks( TestHelper.Monitor, secrets: Secrets() ).ShouldBeTrue();
            texts.ShouldContain( t => t.Contains( "\"AppIdentity:Local:Oidc:Google:ClientSecret\" is a secret of the Compile level: the secret 'Google:ClientSecret' is missing from \"#Dev/Secrets.json\", its development default is burnt in the binary." ) );
        }
        back.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1, "The development default is not a value of its own." );
        back.BinPathConfiguration.CompiledValues["AppIdentity:Local:Oidc:Google:ClientSecret"].ShouldBe( "g00gle-test" );
        // The development host reads the development defaults from its "appsettings.json" (not the burnt one).
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var text = File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldContain( "\"$DEV_DEFAULT\": \"secret\"" );
        text.ShouldContain( "\"$DEV_DEFAULT\": \"t\"" );
        text.ShouldNotContain( "g00gle-test" );
        // A secret of "#Dev/Secrets.json" wins.
        var given = Load( ckonf );
        DeclareParty( given.Apps.Single() );
        given.ApplyLocks( TestHelper.Monitor, secrets: Secrets( ("Google:ClientSecret", "real") ) ).ShouldBeTrue();
        given.Apps.Single().BinPathConfiguration.CompiledValues["AppIdentity:Local:Oidc:Google:ClientSecret"].ShouldBe( "real" );
        // The build of a deployment: the development defaults are never used, nor projected.
        var deployed = Load( ckonf );
        var deployedBack = deployed.Apps.Single();
        DeclareParty( deployedBack );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            deployed.ApplyLocks( TestHelper.Monitor, secrets: new BuildSecrets( null, "no folder of secrets" ) ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "its value is burnt in the binary, but no folder of secrets" ) );
        }
        deployed.WriteProjections( TestHelper.Monitor, isDeployment: true ).ShouldBeTrue();
        text = File.ReadAllText( deployedBack.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldContain( "\"$SECRET\": \"Duende:ClientSecret\"" );
        text.ShouldNotContain( "$DEV_DEFAULT" );
    }

    [Test]
    public void a_plain_value_where_a_secret_is_declared_is_an_error()
    {
        var app = Load( """
            {
              "App": {
                "AppIdentity": {
                  "FullName": "Sample/$Back",
                  "Defaults": { "Oidc": { "Duende": { "ClientSecret": "secret" } } },
                  "Local": { "Oidc": { "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret" } } } }
                },
                "Demo": { "Password": "pass" }
              }
            }
            """ );
        var back = app.Apps.Single();
        DeclareParty( back );
        back.AddSecretKey( "Demo:Password" );
        var declared = new PackageConfigurationSecret( "AuthCenterOidcFeatureDriver", ["Oidc"], "Party:*:ClientSecret" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeFalse();
            texts.Count( t => t.Contains( "is a secret" ) ).ShouldBe( 2 );
            texts.ShouldContain( t => t.Contains( "Demo:Password\" is a secret (the secret key 'Demo:Password')" ) );
            texts.ShouldContain( t => t.Contains( "Defaults:Oidc:Duende:ClientSecret\" is a secret (the secret 'Party:*:ClientSecret' of 'AuthCenterOidcFeatureDriver')" ) );
        }
    }

    [Test]
    public void the_code_says_which_secret_is_optional_and_the_template_of_its_development_default()
    {
        const string ckonf = """
            {
              "SqlServer": { "Databases": { "histoDB": { "ConnectionString": { "$SECRET": "Db:Histo" } } } },
              "App": {
                "AppIdentity": {
                  "FullName": "Sample/$Back",
                  "Local": { "Ticket": { "$SECRET": "Enlist:Back" },
                             "Oidc": { "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret", "$DEV_DEFAULT": "kept" } },
                                       "Duende": { "ClientSecret": { "$SECRET?": "Duende:ClientSecret" } } } }
                },
                "Demo": { "Password": { "$SECRET": "Demo:Password" } }
              }
            }
            """;
        static AppContextConfiguration Declare( AppContextConfiguration app )
        {
            var back = app.Apps.Single();
            DeclareParty( back );
            back.AddSecretKey( "AppIdentity:Local:Ticket", isOptional: true );
            back.AddSecretKey( "Demo:Password", isOptional: true, devDefault: "pass-{AppContext}" );
            // A configurable real object: the engine reads its section at the root of the AppContext.
            back.AddSecretKey( "SqlServer:Databases:*:ConnectionString", devDefault: "Server=.;Database={Domain}_{AppContext}_{Entry}" );
            return app;
        }
        var declared = new PackageConfigurationSecret( "AuthCenterOidcFeatureDriver", ["Oidc"], "Party:*:ClientSecret", IsOptional: false, DevDefault: "d" );

        var app = Declare( Load( ckonf ) );
        app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeTrue();
        app.ApplySecretDeclarations( TestHelper.Monitor, _ => [declared], isDeployment: false, domain: "Sample/Auth3" ).ShouldBeTrue();
        var back = app.Apps.Single();
        back.Configuration["AppIdentity:Local:Ticket:$SECRET?"].ShouldBe( "Enlist:Back" );
        back.Configuration["AppIdentity:Local:Ticket:$SECRET"].ShouldBeNull();
        back.Configuration["Demo:Password:$SECRET?"].ShouldBe( "Demo:Password" );
        back.Configuration["Demo:Password:$DEV_DEFAULT"].ShouldBe( "pass-Backs" );
        // A required secret: the code decides, the optional handle becomes a required one.
        back.Configuration["AppIdentity:Local:Oidc:Duende:ClientSecret:$SECRET"].ShouldBe( "Duende:ClientSecret" );
        back.Configuration["AppIdentity:Local:Oidc:Duende:ClientSecret:$DEV_DEFAULT"].ShouldBe( "d" );
        back.Configuration["AppIdentity:Local:Oidc:Google:ClientSecret:$DEV_DEFAULT"].ShouldBe( "kept", "A written development default wins." );
        // The engine's view.
        app.Configuration["SqlServer:Databases:histoDB:ConnectionString:$DEV_DEFAULT"].ShouldBe( "Server=.;Database=Sample_Auth3_Backs_histoDB" );
        app.Configuration["App:AppIdentity:Local:Ticket:$SECRET?"].ShouldBe( "Enlist:Back" );
        app.WriteProjections( TestHelper.Monitor ).ShouldBeTrue();
        var text = File.ReadAllText( back.HostProjectPath.AppendPart( "appsettings.json" ) );
        text.ShouldContain( "\"$SECRET?\": \"Enlist:Back\"" );
        text.ShouldContain( "\"$DEV_DEFAULT\": \"pass-Backs\"" );

        // The build of a deployment: no development default.
        var deployed = Declare( Load( ckonf ) );
        deployed.ApplySecretDeclarations( TestHelper.Monitor, _ => [declared], isDeployment: true, domain: "Sample/Auth3" ).ShouldBeTrue();
        deployed.Apps.Single().Configuration["Demo:Password:$SECRET?"].ShouldBe( "Demo:Password" );
        deployed.Apps.Single().Configuration["Demo:Password:$DEV_DEFAULT"].ShouldBeNull();

        // The placeholders of an instance are for a fleet App only.
        var placeholder = Load( ckonf );
        placeholder.Apps.Single().AddSecretKey( "Demo:Password", devDefault: "pass-{Name}" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            placeholder.ApplySecretDeclarations( TestHelper.Monitor, null, isDeployment: false, domain: null ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "has a placeholder of an instance: only a fleet App uses them" ) );
        }
    }

    [Test]
    public void a_declaration_without_a_known_kind_of_anchors_is_an_error()
    {
        var app = Load( """{ "App": { "AppIdentity": { "FullName": "Sample/$Back" } } }""" );
        var declared = new PackageConfigurationSecret( "X", ["Oidc"], "ClientSecret" );
        app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeFalse();
        // A kind that no contributor declares.
        declared = new PackageConfigurationSecret( "X", ["Oidc"], "Party:ClientSecret" );
        app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeFalse();
        // Declared, even without an anchor of this kind: it applies to nothing.
        app.Apps.Single().DeclareKnownSectionKinds( ["Party"] );
        app.CheckSecrets( TestHelper.Monitor, _ => [declared] ).ShouldBeTrue();
    }

    [Test]
    public void the_secrets_file_is_flattened_into_names()
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppBuilder.Tests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( root );
        var file = root.AppendPart( ConfigurationSecret.DevFileName );
        File.WriteAllText( file, """
            {
              // The development secrets.
              "Duende": { "ClientSecret": "secret" },
              "Db": "Server=.;Database=X;Integrated Security=True",
              "Port:Number": 3712,
            }
            """ );
        ConfigurationSecret.TryReadFile( file, out var secrets, out var error ).ShouldBeTrue( error );
        secrets.Count.ShouldBe( 3 );
        secrets["duende:clientsecret"].ShouldBe( "secret" );
        secrets["Db"].ShouldBe( "Server=.;Database=X;Integrated Security=True" );
        secrets["Port:Number"].ShouldBe( "3712" );

        ConfigurationSecret.TryReadFile( root.AppendPart( "Missing.json" ), out var none, out _ ).ShouldBeTrue();
        none.ShouldBeEmpty();

        File.WriteAllText( file, """{ "A": [ "x" ] }""" );
        ConfigurationSecret.TryReadFile( file, out _, out error ).ShouldBeFalse();
        error.ShouldContain( "a secret is a string, a number or a boolean" );
        File.WriteAllText( file, """{ "Bad Name": "x" }""" );
        ConfigurationSecret.TryReadFile( file, out _, out error ).ShouldBeFalse();
        error.ShouldContain( "Invalid secret name 'Bad Name'" );
    }

    [Test]
    public void the_handles_of_a_fleet_may_use_its_placeholders()
    {
        var app = Load( """
            {
              "App": { "Instances": [ "Red", "Blue" ], "MaxInstanceCount": 3,
                       "AppIdentity": { "FullName": "Sample/$Back-{Name}",
                                        "Local": { "Key": { "$SECRET": "Back:{Name}:Key" }, "Other": { "$SECRET": "Back-{Index}" } } } }
            }
            """ );
        app.CheckSecrets( TestHelper.Monitor ).ShouldBeTrue();

        var bad = Load( """
            {
              "App": { "InstanceCount": 2,
                       "AppIdentity": { "FullName": "Sample/$Back-{Name}", "Local": { "Key": { "$SECRET": "Back {Name}" } } } }
            }
            """ );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            bad.CheckSecrets( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "Invalid secret name 'Back 1'" ) && t.Contains( "resolved for an instance" ) );
        }
    }

    [TestCase( "Duende:ClientSecret", true )]
    [TestCase( "A_b-3", true )]
    [TestCase( "", false )]
    [TestCase( "A:", false )]
    [TestCase( "A.B", false )]
    [TestCase( "A B", false )]
    public void secret_names( string name, bool valid )
    {
        ConfigurationSecret.IsValidName( name ).ShouldBe( valid );
    }
}
