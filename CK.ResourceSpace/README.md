# Resource space

A set of packages, each carrying resources, topologically ordered, and projected onto a target - a
folder on disk, or anything that accepts a stream. This package owns the ordering and the projection
machinery; what a resource *means* is left to the handlers.

## A space is built in four steps, and each one hands over a different object.

```csharp
var config = new ResSpaceConfiguration();
var dA = config.RegisterPackage( monitor, "A", default, resStore, resAfterStore, false );
var dD = config.RegisterPackage( monitor, "D", default, resStore2, resAfterStore2, false );
dD.Requires.Add( dA );

var collector = config.Build( monitor );                                // ResSpaceCollector
var spaceData = new ResSpaceDataBuilder( collector ).Build( monitor );   // ResSpaceData
var builder = new ResSpaceBuilder( spaceData );
builder.RegisterHandler( monitor, someHandler );
var space = builder.Build( monitor );                                   // ResSpace
space.Install( monitor );
```

The two `Build` methods that can fail return `null` and log the reason rather than throwing, so the
return value is the thing to test. Bad *arguments* are a different matter and do throw, but only in
the setters and the register methods - `Throw.CheckArgument` on `AppResourcesLocalPath` and
`LiveStatePath`, `Throw.CheckNotNullArgument` on `GeneratedCodeContainer` and on a handler being
registered. No `Build` guards its monitor. The steps are not ceremony: they mark the points where
something becomes immutable.

| Step | What it is for |
|------|----------------|
| [`ResSpaceConfiguration`](Builder/Collector/ResSpaceConfiguration.cs) | registering packages in any order, and the space-wide settings |
| [`ResSpaceCollector`](Builder/Collector/ResSpaceCollector.cs) | the same registrar, carried forward - descriptors are still mutable |
| [`ResSpaceDataBuilder`](Builder/Data/ResSpaceDataBuilder.cs) | the topological sort; produces the final [`ResPackage`](ResPackage.cs) set |
| [`ResSpaceBuilder`](Builder/ResSpaceBuilder.cs) | registering handlers, and initializing them against the sorted packages |

The first step is the odd one: `ResSpaceConfiguration.Build` is typed `ResSpaceCollector?` but its
body has no failure path - it always returns a collector wrapping the *same* `CoreCollector`
instance. Registrations are closed later, by `ResSpaceDataBuilder.Build`. So the null check on that
first call is defensive, not a real branch.

The generated code container is the reason for the last two being separate. It can be assigned
only once, on any of these four objects or on the `ResSpaceData` that sits between the last two.
`ResSpaceBuilder.GeneratedCodeContainer` is the last chance to assign it: a code generator can then
produce its code *from* the topologically ordered packages it has just been given.

## Every space has a head and a tail you never register.

The sort always inserts two packages: `<Code>` first, `<App>` last. `<Code>` carries the generated
code container, `<App>` carries the application's own local resources
(`ResSpaceConfiguration.AppResourcesLocalPath`). They are not in `ResSpaceCollector.Packages` - the
data builder creates them - and they are reachable as `ResCoreData.CodePackage` and
`ResCoreData.AppPackage`.

So a space of four unconstrained packages orders as:

```
<Code>, A, B, C, D, <App>
```

Determinism when the graph leaves a choice comes from the name: `RevertOrderingNames` sorts
descending instead of ascending, and the fixtures assert both. That switch is a diagnostic - if a
build succeeds one way and fails the other, the graph is missing a constraint.

## A package has two resource sets because its children sit between them.

[`ResPackage.Resources`](ResPackage.cs) and `ResPackage.AfterResources` are the "head" and the "tail"
of the same package, and `Children` are ordered *inside* them. With `A` containing `B` and `C`:

```
Before <Code>, After <Code>,
Before A, Before B, After B, Before C, After C, After A,
Before D, After D,
Before <App>, After <App>
```

That is `ResCoreData.AllPackageResources` verbatim, from
[`TopologicalSorterTests.with_children`](../Tests/CK.ResourceSpace.Tests/TopologicalSorterTests.cs).
A package that contains others can therefore state something before them and override them after -
which is what `Reachables` (head point of view, children excluded) and `AfterReachables` (tail point
of view) express. `AfterReachables` extends `Reachables` with the `Children` and each child's own
`AfterReachables`, so a grandchild's own children are in there too.

`Requires` and `Children` are exclusive: a child is not a requirement and a requirement is not a
child. `RequiredBy` declares the reverse edge, and a package requiring or being required by itself is
silently ignored rather than rejected.

Two failures are worth recognizing by their message. An item contained in two packages:

```
Multiple package error: 'E' is contained in 'B' and 'A' that are both Packages (and not Groups).
```

and a group cycle, which reports the path rather than the cycle length:

```
Cyclic dependency error:
'A' contains 'E', 'B' contains 'E', 'A' requires 'B'
```

A group (`ResPackageDescriptor.IsGroup`) is the escape hatch for the first: several *independent*
groups may contain the same item, several *packages* may not. Independent is the operative word - the
cyclic message above comes from a fixture where two groups sharing an item are also related by a
`Requires`, and that is refused.

## Optional packages are kept only when a required one reaches them.

`RegisterPackage( monitor, type )` reads the relations from the type's attributes: the `[Package]`,
`[Requires]`, `[RequiredBy]`, `[Children]` and `[Groups]` attributes (name based and generic), their
`[Optional...]` variants, and any attribute that implements `IResourceGroupTopologyAttribute`
(see [CK.ResourceSpace.Abstractions](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.ResourceSpace.Abstractions/README.md)).

A package registered with `isOptional: true` (or, by default, decorated with an `IOptionalResourceGroupAttribute`
whose `IsOptional` is true) is dropped by the sort unless a required package reaches it. Reaching is **forward
only**: a kept package keeps the targets of its required references (its package, `Requires`, `RequiredBy`,
`Children`, `Groups`) and of its `ICachedType.AlsoRegisterTypes` (an unregistered one is registered as required, an
optional one is no more optional). A package that declares a `RequiredBy` or a `Groups` to a kept package is not kept
because of it, and an `[Optional...]` reference never keeps anything. The `ICachedType.OptionalAlsoRegisterTypes` of a
kept package are registered with their own optionality when they are not registered yet, and never promoted: an opt-in
type stays optional until something requires it.
Only the also registered types that are resource groups (`IResourceGroup`) are packages of the space: the other ones
(like the service that handles an attribute of the package) are registered for other engines and the space ignores
them, as the targets of the topology attributes are resource groups.
A required reference to an unregistered package fails, unless a `ResSpaceConfiguration.PackageResolver` registers it.

[`ResPackageClosure.Compute`](Builder/ResPackageClosure.cs) computes this set from the types alone, before any
descriptor exists: given the candidate types and the roots (the ones that will be registered as required), it
returns the typed packages the space will keep, or null when a required reference cannot be resolved among the
candidates. A relation or a name mapping added to a descriptor by code (`ResPackageDescriptor.Requires` is mutable,
`ResPackageDescriptor.AddSingleMapping` maps a name) is not seen by it: to be known in advance, a relation must be
declared by an attribute.

## Abstractions are mapped to their implementations, automatically.

A typed package is mapped to the abstractions it implements, as computed once by the type cache
(`ICachedType.TryGetMapping`, see the mapping contracts of
[CK.Abstractions](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.Abstractions/Core/README.md#mappings-isinglemappingattribute-imultiplemappingattribute-and-inotmappedattribute)):
the single and multiple abstractions (interfaces or abstract classes) that are `IResourceGroup`. The mapping is
automatic, the membership is not: an abstraction never registers a package, and a reference to an abstraction
follows these rules.

- **A reference to a single abstraction** resolves to its implementation among the registered packages: the only one
  registered as required (before any promotion), otherwise the only one registered. Otherwise a required reference
  is an error ("Ambiguous single abstraction" or no implementation). This is how a configuration chooses: two
  configurations register different implementations as required. After the sort, a single abstraction cannot have
  more than one kept implementation. The kept implementation is indexed by the abstraction in `ResCoreData.PackageIndex`.
- **A reference to a multiple abstraction never keeps a package** (like an `[Optional...]` one): once the optional
  packages are removed, it is expanded to the kept implementations. `Requires<IPlugin>` comes after all the kept
  plugins, `Children<IPlugin>` contains them. `ResCoreData.MultipleMappings` maps each multiple abstraction to its
  kept implementations, in the topological order.
- **An abstraction cannot be registered** as a package, and a package cannot be the `[Package]` of a multiple one.
- **A not mapped package** (`INotMappedAttribute`) is not an implementation of its abstractions: only its own type
  can reach it. Registered as optional, it is kept only if something references its type.

A plugin requires its host, so the host must not reference its plugins' abstraction; a package that comes after the plugins can. A plugin
that requires a host referencing its multiple abstraction (by `Children` or `Requires`) is a cycle as soon as both
are kept; this is an error at registration time, whatever the selection:

```
'HostPlugin' requires 'Host' that references 'IHostPlugin' (in its Children), a multiple abstraction that 'HostPlugin' implements.
```

A longer cycle that goes through an expanded relationship names the abstraction: `'Gatherer' requires 'CyclingPlugin' (through 'ICyclingPlugin')`.

## The relations of a type are read by one reader, inside a space or not.

[`ResPackageRelationReader.Read`](Builder/ResPackageRelationReader.cs) reads the topology attributes of a type: the name
based and generic `[Requires]`, `[RequiredBy]`, `[Children]`, `[Groups]` and `[Package]`, their `[Optional...]` variants
and the `IResourceGroupTopologyAttribute`s. It checks what the space checks (at most one package, a target that is an
`IResourceGroup`, a package that is an `IResourcePackage`) and hands each relation to an `IResPackageRelationVisitor`
(a struct: no list is allocated) as a `ResRelationKind` and a `ResPackageDescriptor.Ref`, with the monitor of the read.

```csharp
struct Requirements : IResPackageRelationVisitor
{
    public List<ResPackageDescriptor.Ref> Requires;
    public void OnPackage( IActivityMonitor monitor, ResPackageDescriptor.Ref package ) { }
    public void OnRelation( IActivityMonitor monitor, ResRelationKind kind, ResPackageDescriptor.Ref target )
    {
        if( kind == ResRelationKind.Requires ) Requires.Add( target );
    }
}

var v = new Requirements { Requires = new() };
if( !ResPackageRelationReader.Read( monitor, typeCache.Get( typeof( MyPackage ) ), ref v ) ) return false;
```

The registration of a package uses it, and so do the tools that need the relations without building a space: the
catalog of the configurator shows them, the App builder orders its contributors with them. There is one reading of
the rules.

## A space has a scope: what exists, and what concerns it.

Several spaces can be built from the same types, each one for its own aspect (TypeScript packages, locale packages...),
and a type's relations may point to the types of another space. Two independent settings say how a space sees them:

- **The allowed types: what exists.** The `allowedTypes` of `ResSpaceConfiguration( typeCache, allowedTypes )`. A type
  that is not allowed doesn't exist for the space: registering it is an error, and so is a required reference to it
  (`The Requires reference to '...' cannot be resolved: this type is not allowed in this space.`), that no
  `PackageResolver` is asked to resolve. An optional reference to it is ignored.
- **The compatibility rule: what concerns the space.** [`IResPackageDescriptorResolver.IsCompatible`](Builder/ITypedResPackageResolver.cs)
  (true by default). A reference to an incompatible type (Package, Requires, RequiredBy, Children, Groups or an
  `AlsoRegisterTypes` that is a resource group), optional or not, allowed or not, is silently ignored: it concerns
  another space. Registering an incompatible type is an error. An abstraction is expanded to its registered
  implementations, that are compatible by construction. Name based references have no type: the rule doesn't apply to
  them.

`ResPackageClosure.Compute` takes the same rule (its `isCompatible` parameter) and stays the exact closure of the space.

The price of the scope: a path through an ignored type is lost. If `A` requires `S` that requires `B`, and `S` is out of
the space's scope, the space doesn't order `A` after `B`: within a space, a constraint must be stated within its scope.

## The options of an owner are ordered by an island.

The options of the configurable types (`IConfigurableOption<TOwner>` of CK.Abstractions) are ordered by a small space
per owner, an island: [`ConfigurableOptions`](Builder/ConfigurableOptions.cs) is shared by the levels that have options
(the App builder for the aspects, the AppIdentity engine for the party components).

- `ConfigurableOptions.TryCollect` finds the options of a level in a type set: the concrete classes that implement
  `IConfigurableOption<TOwner>` once, with an owner assignable to one of the level's owner kinds, decorated with exactly
  one `IConfigurableOptionAttribute` (whose `OwnerKind` accepts the owner) and that have one public constructor without
  `IConfiguration` parameter (an option takes its configuration model or nothing, never a raw section).
- `ConfigurableOptions.TryOrder` orders the options of one owner: they are the allowed types of the island, its
  compatibility rule is "an option of an owner assignable from this owner" (a relation to the option of another owner is
  ignored). The names are unique among the options of an owner. A non optional relation also means "only with it": the
  result gives the names that each option requires (`OrderedConfigurableOption.Requires`), what the selection of the
  enabled options checks (`ConfigurationOptionSelector` of CK.Configuration).

## Handlers project, installers write, and that is the whole contract.

A handler is registered on the `ResSpaceBuilder` and initialized by `Build()` once the packages are
final; its job is to turn the available resources into a final projection ready to be installed. Two
base classes, and the choice is made by how the handler recognizes its resources:

```csharp
protected ResourceSpaceFileHandler( IResourceSpaceItemInstaller? installer, params ImmutableArray<string> fileExtensions )
protected ResourceSpaceFolderHandler( IResourceSpaceItemInstaller? installer, string rootFolderName )
```

Both then implement `Initialize` and `Install`. A handler that fails to initialize aborts
`ResSpaceBuilder.Build()`, which returns null - nothing is installed.

Registration is deliberately not symmetric: two folder handlers claiming the same `RootFolderName` is
an **error** and `RegisterHandler` returns false, while two file handlers sharing a file extension is
only a **warning**. The reason is in [`Handler/README.md`](Handler/README.md) - a resource may
legitimately be handled by more than one handler, and a `.t` transformation file is the case that
forces it.

Both of those are about two *different* handler objects. Registering the very same instance twice is
neither: it warns `Duplicate handler registration for '...'. Ignored.` and returns true.

`ResSpace` builds a `FolderExclusion` from the registered folder handlers and passes it to every file
handler's `Initialize`, so a file handler can skip what a folder handler already claims. Note that it
is *passed*, not applied: calling `IsExcluded` is the handler's own responsibility, and a handler that
ignores the parameter will happily see those files. The Live side has no equivalent at all -
`ILiveUpdater.OnChange` relies instead on folder updaters being called first and returning true for
anything under their root folder.

Installers are dumb on purpose: [`IResourceSpaceItemInstaller`](Installer/IResourceSpaceItemInstaller.cs)
is `Open`, `PushSubPath`, three `Write` overloads, `OpenWriteStream` and `Close`. They are not
composable and cannot be chained - the handler is where selection complexity belongs.
[`FileSystemInstaller`](Installer/FileSystemInstaller.cs) writes to a folder;
[`InitialFileSystemInstaller`](Installer/InitialFileSystemInstaller.cs) additionally collects what was
already there and deletes, on success only, whatever it did not write. That deferred cleanup exists so
the target folder is updated in place rather than destroyed and recreated, which would wake every file
watcher pointed at it.

## Cached per-package data is three methods, and only one of them cannot fail.

[`ResPackageDataCache<T>`](ResPackageDataCache.cs) is a template method that associates an immutable
`T` to each package, computed once and reused:

```csharp
protected abstract T? Create( IActivityMonitor monitor, ResPackage package );
protected abstract T? Combine( IActivityMonitor monitor, IResPackageResources resources, T data );
protected abstract T  Aggregate( T data1, T data2 );
```

`Create` initializes packages that have no `Reachables`, `Combine` applies one resource set to an
existing value, and `Aggregate` merges two independent branches. The asymmetry is the contract:
`Create` and `Combine` return null to signal failure, `Aggregate` **cannot fail** - so an aggregation
that is somehow invalid has to surface inside `T`, not as a null. A `T` that has no way to represent
"these two disagree" makes that impossible to honour.

`InvalidateCache` walks from a local resource set up to `<App>`, which is what makes the Live side
cheap: a changed file invalidates one path through the graph, not the graph.

For two concrete folder handlers built on this cache, see
[CK.ResourceSpace.Assets](../CK.ResourceSpace.Assets/README.md) and
[CK.ResourceSpace.Globalization](../CK.ResourceSpace.Globalization/README.md). They share the same
shape: same constructor pattern, same `ResPackageDataCache<T>` with three methods, same "an ambiguity
fails the initialization and aborts the whole build" rule, same Live support enabled only when
installing through a `FileSystemInstaller`. What differs is `T` - a set of files versus a tree of
translations.

## The Live state is written at install time, and disabled by a string.

`ResSpace.Install` writes `LiveState.dat` into `ResCoreData.LiveStatePath` - defaulting to
`AppResourcesLocalPath/.ck-watch/`, created with a `.gitignore` containing `*`.

`ResSpaceCollector.NoLiveState` (the literal `"none"`) is the `LiveStatePath` marker for "no Live
state", and the value it takes when neither `LiveStatePath` nor `AppResourcesLocalPath` is set.

Two more conditions turn it off in practice, and both only log: no local package and no
`AppResourcesLocalPath` (`WatchRoot` is null, so there is nothing to watch), or no registered handler
that implements [`ILiveResourceSpaceHandler`](Live/ILiveResourceSpaceHandler.cs) with
`DisableLiveUpdate` false. `Install` still returns true in both cases - a missing Live state is not an
install failure.

`ILiveResourceSpaceHandler.ReadLiveState` is the restore side, and it *should* be `static abstract`.
It is `static virtual` returning null, because of [csharplang#5955](https://github.com/dotnet/csharplang/issues/5955),
so a specialized handler that forgets to implement it compiles and then has no Live support.

## Requires.

- [CK.EmbeddedResources](https://github.com/signature-opensource/CK-EmbeddedResources/blob/stable/CK.EmbeddedResources/README.md) for `IResourceContainer` and the `[EmbeddedResourceType]`
  declaration that `RegisterPackage( monitor, type )` reads.
- [CK.ResourceSpace.Abstractions](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.ResourceSpace.Abstractions/README.md)
  for `IResourcePackage` and the topology declarations (`[Requires<>]`, `[Package<>]`, `[Children<>]`...,
  `IResourceGroupTopologyAttribute`).
- `CK.TypeCache` for `GlobalTypeCache` and `ICachedType`.
- [CK.BinarySerialization.Sliced](https://github.com/signature-opensource/CK-BinarySerialization/blob/stable/CK.BinarySerialization.Sliced/README.md) for the Live state and the serialization of `ResCoreData`.
