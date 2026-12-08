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

    // An attribute class that brings A (required) and D (optional) wherever it is used.
    [AlsoRegisterType<A>, OptionalAlsoRegisterType<D>]
    [System.AttributeUsage( System.AttributeTargets.All )]
    sealed class BringsAttribute : System.Attribute { }

    [Brings]
    sealed class OnType { }

    public sealed class OnMembers
    {
        [Brings]
        public void M1() { }

        [Brings]
        public int P { get; set; }
    }

    // A non-public member brings nothing (an engine attribute on it is an error of the engine).
    public sealed class HiddenOnly
    {
        [Brings]
        void Hidden() { }
    }

    public class BaseWithMember
    {
        [Brings]
        public virtual void M() { }
    }

    public sealed class Derived : BaseWithMember { }

    public interface IWithMember
    {
        [Brings]
        void M();
    }

    public sealed class Implementation : IWithMember
    {
        public void M() { }
    }

    public sealed class Nothing
    {
        public void M() { }
    }

    [TestCase( typeof( OnType ) )]
    [TestCase( typeof( OnMembers ) )]
    [TestCase( typeof( Derived ) )]
    [TestCase( typeof( IWithMember ) )]
    [TestCase( typeof( Implementation ) )]
    public void an_attribute_class_brings_its_types_where_it_is_used( System.Type type )
    {
        var cache = new GlobalTypeCache();
        var t = cache.Get( type );
        t.AlsoRegisterTypes.Select( t => t.Type ).ShouldBe( [typeof( A )], "Once, even when used on several members." );
        t.OptionalAlsoRegisterTypes.Select( t => t.Type ).ShouldBe( [typeof( D )] );
        cache.Get( typeof( Nothing ) ).AlsoRegisterTypes.ShouldBeEmpty();
        cache.Get( typeof( HiddenOnly ) ).AlsoRegisterTypes.ShouldBeEmpty();
    }
}
