using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.ResourceSpace.Tests
{
    using AlsoRegister;

    [TestFixture]
    public class AlsoRegisterTypeTests
    {
        static string[] KeptNames( ResSpaceConfiguration config )
        {
            var collector = config.Build( TestHelper.Monitor ).ShouldNotBeNull();
            var coreData = new ResSpaceDataBuilder( collector ).Build( TestHelper.Monitor ).ShouldNotBeNull().CoreData;
            return coreData.Packages.Select( p => p.Type?.Type.Name ).Where( n => n != null ).Order().ToArray()!;
        }

        [Test]
        public void an_AlsoRegisterType_target_is_registered_as_required_with_its_own_also_types()
        {
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( Root ), isOptional: false ).ShouldNotBeNull();
            // Also and AlsoOfAlso are not registered: the build registers them.
            KeptNames( config ).ShouldBe( ["Also", "AlsoOfAlso", "Root"] );
        }

        [Test]
        public void an_AlsoRegisterType_target_registered_as_optional_is_no_more_optional()
        {
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( Root ), isOptional: false ).ShouldNotBeNull();
            config.RegisterPackage( TestHelper.Monitor, typeof( Also ), isOptional: true ).ShouldNotBeNull();
            KeptNames( config ).ShouldBe( ["Also", "AlsoOfAlso", "Root"] );
        }

        [Test]
        public void an_OptionalAlsoRegisterType_target_is_registered_with_its_own_optionality()
        {
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( OptionalRoot ), isOptional: false ).ShouldNotBeNull();
            // PlainTarget is not optional by itself: kept. OptInTarget is optional by itself: registered, then dropped.
            KeptNames( config ).ShouldBe( ["OptionalRoot", "PlainTarget"] );
        }

        [Test]
        public void an_OptionalAlsoRegisterType_never_promotes_an_optional_package()
        {
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( OptionalRoot ), isOptional: false ).ShouldNotBeNull();
            config.RegisterPackage( TestHelper.Monitor, typeof( PlainTarget ), isOptional: true ).ShouldNotBeNull();
            KeptNames( config ).ShouldBe( ["OptionalRoot"] );
        }

        [Test]
        public void an_opt_in_target_is_kept_when_something_requires_it()
        {
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( OptionalRoot ), isOptional: false ).ShouldNotBeNull();
            config.RegisterPackage( TestHelper.Monitor, typeof( RequiresOptIn ), isOptional: false ).ShouldNotBeNull();
            KeptNames( config ).ShouldBe( ["OptInTarget", "OptionalRoot", "PlainTarget", "RequiresOptIn"] );
        }

        [Test]
        public void an_also_registered_type_that_is_not_a_resource_group_is_not_a_package()
        {
            // ServicesRoot also registers PlainService, OptionalService (optionally) and OtherService (through its attribute,
            // the way an attribute brings the service that handles it): they are registered for other engines.
            var config = new ResSpaceConfiguration();
            config.RegisterPackage( TestHelper.Monitor, typeof( ServicesRoot ), isOptional: false ).ShouldNotBeNull();
            KeptNames( config ).ShouldBe( ["ServicesRoot"] );

            var closure = ResPackageClosureTests.CheckSameAsResSpace( [typeof( ServicesRoot )], [typeof( ServicesRoot )] );
            ResPackageClosureTests.Names( closure ).ShouldBe( ["ServicesRoot"] );
        }
    }
}

namespace CK.ResourceSpace.Tests.AlsoRegister
{
    [EmbeddedResourceType, AlsoRegisterType<Also>] sealed class Root : IResourcePackage { }
    [EmbeddedResourceType, AlsoRegisterType<AlsoOfAlso>] sealed class Also : IResourcePackage { }
    [EmbeddedResourceType] sealed class AlsoOfAlso : IResourcePackage { }

    sealed class OptInAttribute : Attribute, IOptionalResourceGroupAttribute
    {
        public bool IsOptional => true;
    }

    [EmbeddedResourceType, OptionalAlsoRegisterType<PlainTarget, OptInTarget>] sealed class OptionalRoot : IResourcePackage { }
    [EmbeddedResourceType] sealed class PlainTarget : IResourcePackage { }
    [EmbeddedResourceType, OptIn] sealed class OptInTarget : IResourcePackage { }
    [EmbeddedResourceType, Requires<OptInTarget>] sealed class RequiresOptIn : IResourcePackage { }

    sealed class PlainService { }
    sealed class OptionalService { }
    sealed class OtherService { }

    [AttributeUsage( AttributeTargets.Class ), AlsoRegisterType<OtherService>]
    sealed class BringsOtherServiceAttribute : Attribute { }

    [EmbeddedResourceType, AlsoRegisterType<PlainService>, OptionalAlsoRegisterType<OptionalService>, BringsOtherService]
    sealed class ServicesRoot : IResourcePackage { }
}
