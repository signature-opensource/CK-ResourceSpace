using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System.Collections.Generic;
using System.Xml.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Engine.Configuration.Tests;

[TestFixture]
public class TypeSetConfigurationTests
{
    public class SomeType { }

    [Test]
    public void the_types_are_in_the_xml()
    {
        var c = new EngineConfiguration();
        var s = new TypeSetConfiguration( "$Party" ) { Parent = "Root" };
        s.Types.Add( typeof( SomeType ) );
        s.ExcludedTypes.Add( typeof( SpecializedType ) );
        s.Assemblies.Add( "Acme.Front" );
        s.RootSectionKind = "Client";
        s.DeclaredKeys.Add( "NgApp", true );
        s.DeclaredKeys.Add( "NgApp:Option", false );
        c.FirstBinPath.AddTypeSet( new TypeSetConfiguration( "Root" ) );
        c.FirstBinPath.AddTypeSet( s );
        var xml = c.ToXml();
        var back = new EngineConfiguration( xml ).FirstBinPath.FindTypeSet( "$Party" ).ShouldNotBeNull();
        back.Types.ShouldBe( [typeof( SomeType )] );
        back.ExcludedTypes.ShouldBe( [typeof( SpecializedType )] );
        back.Assemblies.ShouldBe( ["Acme.Front"] );
        back.RootSectionKind.ShouldBe( "Client" );
        back.DeclaredKeys.ShouldBe( new Dictionary<string, bool> { { "NgApp", true }, { "NgApp:Option", false } }, ignoreOrder: true );
        back.SetEquals( s ).ShouldBeTrue();
        back.GetContentHashCode().ShouldBe( s.GetContentHashCode() );
        XElement.DeepEquals( new EngineConfiguration( xml ).ToXml(), xml ).ShouldBeTrue();
    }

    [Test]
    public void a_set_cannot_add_what_an_ancestor_excludes()
    {
        var c = new EngineConfiguration();
        var party = new TypeSetConfiguration( "$Party" );
        party.ExcludedTypes.Add( typeof( SomeType ) );
        var client = new TypeSetConfiguration( "App" ) { Parent = "$Party" };
        var sub = new TypeSetConfiguration( "Sub" ) { Parent = "App" };
        sub.Types.Add( typeof( SomeType ) );
        c.FirstBinPath.AddTypeSet( party );
        c.FirstBinPath.AddTypeSet( client );
        c.FirstBinPath.AddTypeSet( sub );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.NormalizeConfiguration( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "TypeSet 'Sub'" ) && t.Contains( "that its ancestor TypeSet '$Party' excludes" ) && t.Contains( "SomeType" ) );
        }
    }

    public class SpecializedType : SomeType { }

    [Test]
    public void an_exclusion_excludes_the_specializations()
    {
        var c = new EngineConfiguration();
        c.FirstBinPath.ExcludedTypes.Add( typeof( SomeType ) );
        c.FirstBinPath.Types.Add( typeof( SpecializedType ) );
        var s = new TypeSetConfiguration( "$Party" );
        s.Types.Add( typeof( SpecializedType ) );
        c.FirstBinPath.AddTypeSet( s );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.NormalizeConfiguration( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "SpecializedType" ) && t.Contains( "that is excluded (by" ) && t.Contains( "It is removed and will be ignored." ) );
            texts.ShouldContain( t => t.Contains( "adds the type" ) && t.Contains( "that the BinPath excludes (by" ) );
        }
        c.FirstBinPath.Types.ShouldBeEmpty();
    }

    [Test]
    public void the_parents_cannot_form_a_cycle()
    {
        var c = new EngineConfiguration();
        c.FirstBinPath.AddTypeSet( new TypeSetConfiguration( "A" ) { Parent = "B" } );
        c.FirstBinPath.AddTypeSet( new TypeSetConfiguration( "B" ) { Parent = "A" } );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.NormalizeConfiguration( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "form a cycle" ) );
        }
    }

    [Test]
    public void TryRead_reads_the_type_names_and_applies_the_exclusions_downward()
    {
        var some = typeof( SomeType ).AssemblyQualifiedName;
        var spec = typeof( SpecializedType ).AssemblyQualifiedName;
        var party = ImmutableConfigurationSection.CreateFromJson( "Local", $$"""{ "ExcludedTypes": "{{spec}}", "Other": 3 }""" );
        var p = TypeSetConfiguration.TryRead( TestHelper.Monitor, "$Party", party ).ShouldNotBeNull();
        p.Types.ShouldBeEmpty();
        p.ExcludedTypes.ShouldBe( [typeof( SpecializedType )] );

        var client = ImmutableConfigurationSection.CreateFromJson( "App", $$"""{ "Types": [ "{{some}}" ], "NgApp": true }""" );
        var c = TypeSetConfiguration.TryRead( TestHelper.Monitor, "App", client, p ).ShouldNotBeNull();
        c.Types.ShouldBe( [typeof( SomeType )] );
        c.ExcludedTypes.ShouldBe( [typeof( SpecializedType )] );

        var bad = ImmutableConfigurationSection.CreateFromJson( "App", $$"""{ "Types": [ "{{spec}}", { "Name": "{{some}}" } ] }""" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            TypeSetConfiguration.TryRead( TestHelper.Monitor, "App", bad, p ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( "must be a type name" ) );
            texts.ShouldContain( t => t.Contains( "the exclusions apply downward" ) );
        }
    }

    [Test]
    public void TryRead_reads_the_assembly_globs_of_the_Types_only()
    {
        var client = ImmutableConfigurationSection.CreateFromJson( "App", """{ "Types": [ "*, Acme.Front", " * , Acme.Other " ] }""" );
        var c = TypeSetConfiguration.TryRead( TestHelper.Monitor, "App", client ).ShouldNotBeNull();
        c.Types.ShouldBeEmpty();
        c.Assemblies.ShouldBe( ["Acme.Front", "Acme.Other"], ignoreOrder: true );

        var bad = ImmutableConfigurationSection.CreateFromJson( "App", """{ "ExcludedTypes": [ "*, Acme.Front" ] }""" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            TypeSetConfiguration.TryRead( TestHelper.Monitor, "App", bad ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( "a set accepts \"*, Assembly\" in its \"Types\" only" ) );
        }
    }

    [Test]
    public void ReadDeclaredKeys_reads_the_declarations_and_the_options()
    {
        var client = ImmutableConfigurationSection.CreateFromJson( "App", """
            {
              "Types": [ "*, Acme.Front" ],
              "TypeScript": true,
              "Hosting": false,
              "NgApp": { "DevServerPort": 4201, "Option": true, "Other": false, "Sub": { "X": 1 } },
              "Name": "not a declaration"
            }
            """ );
        var c = new TypeSetConfiguration( "App" );
        c.ReadDeclaredKeys( client, "Client" );
        c.RootSectionKind.ShouldBe( "Client" );
        c.DeclaredKeys.ShouldBe( new Dictionary<string, bool>
        {
            { "TypeScript", true },
            { "Hosting", false },
            { "NgApp", true },
            { "NgApp:Option", true },
            { "NgApp:Other", false },
            { "NgApp:Sub", true }
        }, ignoreOrder: true );
    }
}
