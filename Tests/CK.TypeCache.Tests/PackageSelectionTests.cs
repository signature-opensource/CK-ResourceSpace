using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.TypeCache.Tests;

[TestFixture]
public class PackageSelectionTests
{
    // A package of a fake graph: its direct references and its closure (no [RemoveModel] here unless a test sets it).
    sealed class P
    {
        public P( string name, params P[] references )
        {
            Name = name;
            References = references;
            Closure = new HashSet<P>( references.SelectMany( r => r.Closure.Append( r ) ) );
        }

        public string Name { get; }
        public P[] References { get; }
        public HashSet<P> Closure { get; }
        public override string ToString() => Name;
    }

    static PackageSelection<P> Select( IEnumerable<P> heads, string[] packages, string[] excluded )
        => PackageSelection<P>.Compute( heads, p => p.Name, p => p.Closure, p => p.References, packages, excluded );

    // The App references UserManagement and Mail. UserManagement brings Actor and Zone (Zone brings Actor too),
    // Mail brings Actor.
    static (P Actor, P Zone, P User, P Mail) Graph()
    {
        var actor = new P( "CK.DB.Actor" );
        var zone = new P( "CK.DB.Zone", actor );
        var user = new P( "CK.DB.UserManagement", zone, actor );
        var mail = new P( "CK.Mail", actor );
        return (actor, zone, user, mail);
    }

    [Test]
    public void without_package_every_package_is_in()
    {
        var (actor, zone, user, mail) = Graph();
        var s = Select( [user, mail], [], [] );
        s.Kept.ShouldBe( [actor, zone, user, mail], ignoreOrder: true );
        s.Cut.ShouldBeEmpty();
        s.Unreached.ShouldBeEmpty();
    }

    [Test]
    public void the_packages_are_the_roots_and_the_others_are_out_with_a_warning()
    {
        var (actor, zone, user, mail) = Graph();
        var s = Select( [user, mail], ["CK.Mail"], [] );
        s.Kept.ShouldBe( [actor, mail], ignoreOrder: true );
        // Zone is in the closure of UserManagement: only the "top" one is listed.
        s.Unreached.ShouldBe( [user] );
        s.Keeps( zone ).ShouldBeFalse();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            s.LogProblems( TestHelper.Monitor, "Back" ).ShouldBeTrue();
            texts.ShouldContain( t => t.Contains( "references 1 package(s) that no package of its Types brings: 'CK.DB.UserManagement'" ) );
        }
    }

    [Test]
    public void an_excluded_package_cuts_the_closure_but_a_package_that_another_one_brings_stays()
    {
        var (actor, zone, user, mail) = Graph();
        var s = Select( [user, mail], [], ["CK.DB.Zone"] );
        s.Kept.ShouldBe( [actor, user, mail], ignoreOrder: true );
        s.Cut.ShouldBe( [zone] );

        // Excluding UserManagement: Zone leaves with it (only it brings Zone), Actor stays (Mail brings it).
        s = Select( [user, mail], [], ["CK.DB.UserManagement"] );
        s.Kept.ShouldBe( [actor, mail], ignoreOrder: true );
        s.Cut.ShouldBe( [user, zone], ignoreOrder: true );

        // Excluding Mail too: nothing brings Actor anymore.
        s = Select( [user, mail], [], ["CK.DB.UserManagement", "CK.Mail"] );
        s.Kept.ShouldBeEmpty();
        s.Cut.ShouldBe( [actor, zone, user, mail], ignoreOrder: true );
    }

    [Test]
    public void excluding_a_root_is_a_warning()
    {
        // UserManagement is a head of the BinPath (nothing else brings it): excluding it is removing its reference, with
        // the reference left in the App project. Zone is brought by UserManagement: excluding it is not a warning.
        var (_, _, user, mail) = Graph();
        var s = Select( [user, mail], [], ["CK.DB.UserManagement", "CK.DB.Zone"] );
        s.ExcludedRoots.ShouldBe( [user] );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            s.LogProblems( TestHelper.Monitor, "Back" ).ShouldBeTrue();
            texts.ShouldContain( t => t.Contains( "excludes the package '*, CK.DB.UserManagement' that is one of its roots" ) );
            texts.ShouldNotContain( t => t.Contains( "'*, CK.DB.Zone' that is one of its roots" ) );
        }
        // A written root that is excluded too.
        Select( [user, mail], ["CK.Mail"], ["CK.Mail"] ).ExcludedRoots.ShouldBe( [mail] );
    }

    [Test]
    public void a_direct_reference_survives_the_exclusion_of_a_package_that_also_brings_it()
    {
        // UserManagement references Actor directly and through Zone: excluding Zone keeps Actor.
        var (actor, zone, user, _) = Graph();
        var s = Select( [user], ["CK.DB.UserManagement"], ["CK.DB.Zone"] );
        s.Kept.ShouldBe( [actor, user], ignoreOrder: true );
        s.Cut.ShouldBe( [zone] );
    }

    [Test]
    public void an_unknown_package_is_an_error_and_an_exclusion_that_matches_nothing_a_warning()
    {
        var (_, _, user, mail) = Graph();
        var s = Select( [user, mail], ["CK.Mail", "CK.Nope"], ["CK.DB.Zone", "CK.Other"] );
        s.UnknownPackages.ShouldBe( ["CK.Nope"] );
        // Zone is not in the closure of Mail: excluding it is useless.
        s.UnmatchedExclusions.ShouldBe( ["CK.DB.Zone", "CK.Other"] );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            s.LogProblems( TestHelper.Monitor, "Back" ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "selects the package '*, CK.Nope' but it is not a Model of the BinPath" ) );
            texts.ShouldContain( t => t.Contains( "excludes the package '*, CK.Other' but no package of the BinPath brings it" ) );
        }
    }

    [Test]
    public void a_root_reaches_only_its_own_closure()
    {
        // A [RemoveModel] of the root removes Zone from its closure: walking through UserManagement doesn't bring it back.
        var actor = new P( "CK.DB.Actor" );
        var zone = new P( "CK.DB.Zone", actor );
        var user = new P( "CK.DB.UserManagement", zone, actor );
        var app = new P( "App", user );
        app.Closure.Remove( zone );
        var s = Select( [app], ["App"], [] );
        s.Kept.ShouldBe( [app, user, actor], ignoreOrder: true );
    }
}
