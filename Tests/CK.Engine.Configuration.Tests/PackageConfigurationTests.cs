using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.Xml.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Engine.Configuration.Tests;

[TestFixture]
public class PackageConfigurationTests
{
    static EngineConfiguration Read( string binPath ) => new EngineConfiguration( XElement.Parse( $"<Setup><BinPaths>{binPath}</BinPaths></Setup>" ) );

    [Test]
    public void a_package_is_an_assembly_glob_of_the_types()
    {
        var c = Read( """
            <BinPath Path="bin">
              <Types><Type>*, CK.IO.Actor</Type><Type Kind="IsScoped">CK.Core.IActivityMonitor, CK.ActivityMonitor</Type></Types>
              <ExcludedTypes><Type>*, CK.DB.Zone</Type><Type>CK.Core.IParallelLogger, CK.ActivityMonitor</Type></ExcludedTypes>
            </BinPath>
            """ );
        var b = c.FirstBinPath;
        b.Packages.ShouldBe( ["CK.IO.Actor"] );
        b.ExcludedPackages.ShouldBe( ["CK.DB.Zone"] );
        b.Types.ShouldHaveSingleItem().Type.ShouldBe( typeof( IActivityMonitor ) );
        b.ExcludedTypes.ShouldBe( [typeof( IParallelLogger )] );
        var xml = c.ToXml();
        var back = new EngineConfiguration( xml );
        back.FirstBinPath.Packages.ShouldBe( ["CK.IO.Actor"] );
        back.FirstBinPath.ExcludedPackages.ShouldBe( ["CK.DB.Zone"] );
        XElement.DeepEquals( back.ToXml(), xml ).ShouldBeTrue();
    }

    [TestCase( "<Types><Type>CK.IO.*, CK.IO.Actor</Type></Types>", "a pattern selects a package only" )]
    [TestCase( "<ExcludedTypes><Type>*, CK.IO.*</Type></ExcludedTypes>", "a pattern selects a package only" )]
    [TestCase( "<Types><Type Kind=\"IsScoped\">*, CK.IO.Actor</Type></Types>", "can't have a Kind" )]
    public void only_a_package_is_a_pattern_and_it_has_no_kind( string types, string message )
    {
        Util.Invokable( () => Read( $"<BinPath Path=\"bin\">{types}</BinPath>" ) )
            .ShouldThrow<Exception>().Message.ShouldContain( message );
    }

    [Test]
    public void the_packages_select_among_the_discovered_assemblies()
    {
        var c = Read( """<BinPath Path="bin"><Types><Type>*, CK.IO.Actor</Type><Type>CK.Core.IActivityMonitor, CK.ActivityMonitor</Type></Types></BinPath>""" );
        c.FirstBinPath.DiscoverAssembliesFromPath.ShouldBeFalse();
        c.NormalizeConfiguration( TestHelper.Monitor ).ShouldBeTrue();
        c.FirstBinPath.DiscoverAssembliesFromPath.ShouldBeTrue();
    }

    [Test]
    public void a_package_cannot_be_both_added_and_excluded()
    {
        var c = Read( """<BinPath Path="bin"><Types><Type>*, CK.IO.Actor</Type></Types><ExcludedTypes><Type>*, ck.io.actor</Type></ExcludedTypes></BinPath>""" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.NormalizeConfiguration( TestHelper.Monitor ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "both adds and excludes the package '*, CK.IO.Actor'" ) );
        }
    }
}
