using CK.Core;
using NUnit.Framework;
using Shouldly;
using System.Linq;

namespace CK.TypeCache.Tests;

[TestFixture]
public class AlsoRegisterTypesTests
{
    sealed class A { }
    sealed class B { }
    sealed class C { }
    sealed class D { }

    [AlsoRegisterType<A>, AlsoRegisterType<B, C>, OptionalAlsoRegisterType<D>]
    sealed class Source { }

    [Test]
    public void the_required_and_the_optional_also_types_are_two_arrays()
    {
        var cache = new GlobalTypeCache();
        var source = cache.Get( typeof( Source ) );
        source.AlsoRegisterTypes.Select( t => t.Type ).ShouldBe( [typeof( A ), typeof( B ), typeof( C )], ignoreOrder: true );
        source.OptionalAlsoRegisterTypes.Select( t => t.Type ).ShouldBe( [typeof( D )] );
        // The nullable form is the same.
        source.Nullable.OptionalAlsoRegisterTypes.ShouldBe( source.OptionalAlsoRegisterTypes );
        cache.Get( typeof( A ) ).OptionalAlsoRegisterTypes.ShouldBeEmpty();
    }
}
