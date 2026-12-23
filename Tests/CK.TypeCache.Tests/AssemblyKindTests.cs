using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.TypeCache.Tests;

[TestFixture]
public class AssemblyKindTests
{
    [Test]
    public void SetModel_and_SetEngine_keep_the_other_flags()
    {
        (AssemblyKind.None | AssemblyKind.Excluded).SetModel().ShouldBe( AssemblyKind.Model | AssemblyKind.Excluded );
        (AssemblyKind.ModelDefiner | AssemblyKind.Excluded).SetModel().ShouldBe( AssemblyKind.Model | AssemblyKind.Excluded );
        (AssemblyKind.Engine).SetModel().ShouldBe( AssemblyKind.Model );
        (AssemblyKind.Model | AssemblyKind.Excluded).SetEngine().ShouldBe( AssemblyKind.Engine | AssemblyKind.Excluded );
        (AssemblyKind.ModelDefiner).SetEngine().ShouldBe( AssemblyKind.Engine );
    }

    [Test]
    public void an_excluded_assembly_that_references_a_model_definer_is_an_excluded_model_and_not_a_head()
    {
        // CK.TypeCache.Tests references CK.Abstractions, a model definer: it is a model.
        var config = new EngineConfiguration();
        config.FirstBinPath.Path = TestHelper.BinFolder;
        config.FirstBinPath.DiscoverAssembliesFromPath = true;
        var result = AssemblyCache.Run( TestHelper.Monitor, config );
        result.Success.ShouldBeTrue();
        var tests = result.AssemblyCache.Assemblies.Values.Distinct().Single( a => a.Name == "CK.TypeCache.Tests" );
        tests.Kind.ShouldBe( AssemblyKind.Model );
        result.BinPathGroups.Single().HeadAssemblies.ShouldContain( tests );

        config = new EngineConfiguration();
        config.FirstBinPath.Path = TestHelper.BinFolder;
        config.FirstBinPath.DiscoverAssembliesFromPath = true;
        config.ExcludedAssemblies.Add( "CK.TypeCache.Tests" );
        result = AssemblyCache.Run( TestHelper.Monitor, config );
        result.Success.ShouldBeTrue();
        tests = result.AssemblyCache.Assemblies.Values.Distinct().Single( a => a.Name == "CK.TypeCache.Tests" );
        tests.Kind.ShouldBe( AssemblyKind.Model | AssemblyKind.Excluded );
        result.BinPathGroups.Single().HeadAssemblies.ShouldNotContain( tests );
    }
}
