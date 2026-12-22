using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;

namespace CK.TypeCache.Tests;

[TestFixture]
public class SpaceKindsTests
{
    public interface IScriptSpaceKindAttribute : ISpaceKindAttribute { }

    // A space kind that extends another one: its types are in both spaces.
    public interface IWebSpaceKindAttribute : IScriptSpaceKindAttribute { }

    [AttributeUsage( AttributeTargets.Class, Inherited = false )]
    sealed class ScriptPackageAttribute : Attribute, IScriptSpaceKindAttribute { }

    [AttributeUsage( AttributeTargets.Class, Inherited = false )]
    sealed class WebPackageAttribute : Attribute, IWebSpaceKindAttribute { }

    [ScriptPackage]
    class ScriptPackage { }

    [WebPackage]
    sealed class WebPackage { }

    // The attributes of the base type don't count: a type states its own spaces.
    sealed class DerivedFromScriptPackage : ScriptPackage { }

    sealed class InNoSpace { }

    [Test]
    public void the_space_kinds_of_a_type_are_the_ones_of_its_own_attributes()
    {
        var cache = new GlobalTypeCache();
        cache.Get( typeof( ScriptPackage ) ).GetSpaceKinds().ShouldBe( [typeof( IScriptSpaceKindAttribute )] );
        cache.Get( typeof( WebPackage ) ).GetSpaceKinds().ShouldBe( [typeof( IWebSpaceKindAttribute ), typeof( IScriptSpaceKindAttribute )], ignoreOrder: true );
        cache.Get( typeof( DerivedFromScriptPackage ) ).GetSpaceKinds().ShouldBeEmpty();
        cache.Get( typeof( InNoSpace ) ).GetSpaceKinds().ShouldBeEmpty();
    }
}
