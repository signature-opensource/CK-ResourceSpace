# CK.TypeCache
The assemblies of the BinPaths and the cache of their types. It generates no code: the engines, CK.TypeSet and the
configuration tools use it.

## The AssemblyCache
Collects assemblies, analyzing `IsModelAttribute`, `IsModelDefinerAttribute`, `RemoveModelAttribute` and their referenced assemblies recursively.

Assemblies are considered as sets of types, they are used as a source for the type collector. The `AssemblyCollector` centralizes cached assemblies and
cached types.

The real collectors are the nested `BinPath` that groups similar assembly assembly configurations accross the multiple `BinPathConfiguration`: the work is
done only once if the configuration has the same `Path`, `DiscoverAssembliesFromPath` and `Assemblies` (this is an optimization for the multi-BinPath mode).

## The nested BinPath
A BinPath is defined by:
- Its `BinPathConfiguration.Path`: the _bin_ of a CKomposable project.
- Its `BinPathConfiguration.Assemblies`: a list of assembly names (can be empty).
- and its `BinPathConfiguration.DiscoverAssembliesFromPath` flag.

This hybrid configuration (explicit `Assemblies` and implicit discovering from `Path` directory content) unifies the
experience between tests and regular run contexts. 

Assemblies are always loaded from the `AppContext.BaseDirectory` in the `AssemblyLoadContext.Default`, there is no sandbox or any
assembly load context involved. This collector works in two exclusive ways:

- Explicit mode (typically in test contexts), when there are at least one configured `Assemblies`. 
  It is an error to:
  - Add an assembly name without its corresponding file `Path/name.dll`.
  - Add an assembly that doesn't exist in the `AppContext.BaseDirectory`.
  - Add an assembly whose last write time in `Path` is newer than the one in `AppContext.BaseDirectory`.
  - Add an engine assembly (any assembly that depends on a engine is an engine).
  - Assembly loading error are errors.

  - Each of these explicitly loaded assemblies are "heads": they will provide their types.

- Discover mode (typically in regular CKomposable application), all files in the `Path` are analyzed.
  - Only "*.dll" files are considered.
  - Only their file name matters: the same assembly file name must be available in the `AppContext.BaseDirectory`.
  - When `Path` is not the `AppContext.BaseDirectory`, the last write time of the `Path`'s file must not be newer than the BaseDirectory's one.
  - Assembly loading error are only warnings, not errors (to ignore any native .dlls that may exist).

Models that are not referenced by any CKEngines are the "heads": only them will provide their types. An edge case is when a folder has
no "user Models", when all the Models are "basic" assemblies or purely "model definer" assemblies.
In this case there is no "head". This is sound, there's nothing to process and can be trivially handled by using the Explicit mode.

## The packages of a BinPath

A package is the set of the types of a Model assembly, as the type cache computes them; its closure is the Models that
it references (`CachedAssembly.Models`, the `[RemoveModel]` applied). A BinPath writes packages as `"*, Assembly"` in its
types (`BinPathConfiguration.Packages`, the roots) and in its excluded types (`BinPathConfiguration.ExcludedPackages`).
`PackageSelection.Compute` (from the head assemblies of the BinPath) gives its `PackageSelection<T>`:

- **The roots** are the written packages; without one, the head assemblies: every Model of the BinPath is in.
- **The kept packages** (`Kept`) are the ones that a root reaches without crossing an excluded package: an excluded
  package cuts the closure, its types leave with the packages that only it brings (`Cut`); a package that a kept one
  also brings stays. A root reaches only its own closure.
- **The problems** (`PackageSelection<T>.LogProblems`): a written package that is not a Model of the BinPath is an error
  (its PackageReference is missing); an exclusion that matches nothing is a warning, and so is an excluded root
  (`ExcludedRoots`: a head that nothing else brings, whose reference should be removed instead); with written roots, the Models of
  the BinPath that no root reaches are out of the set, a warning (`Unreached`: a reference that no package selects).

`PackageSelection<T>.Keeps` is true for an assembly that is not a Model of the BinPath (a type that a package adds with
`[AddType]`). `PackageSelection<T>` works on any graph of packages (`T`): the engine (CK.TypeSet) and the worker of the
configurator compute the packages of an App with it.

## BinPath similarity
Multiple BinPaths can be involved in a CKomposition: more than one application can be CKomposed from the same code base, each of them
based on a subset of the "whole application".

// TO BE DETAILED.

# TypeCache
Assemblies are sets of types but a type is not really contained in one assembly. The transitive closure of what defines a type
spans accross multiple assemblies: base types, interfaces, enums, even parameter types usually come from external (dependent) assemblies.

To be able to reason on type sets, the first step is to consider the assemblies and collect the types they declare, ignoring any _implied_ types.
The assembly itself can alter the types it chooses to expose thanks to assembly attributes like the `[ExcludeCKType]` and `[RegisterCKType]` attributes.

For performance reasons, the initial type set of an assembly is built while the assemblies are recursively discovered. Once the assemblies are
discovered, we have 



## Mappings
`ICachedType.TryGetMapping( monitor, out CachedTypeMapping? mapping )` computes once, for every engine and every BinPath, how a type
takes part in the mappings of abstractions to implementations. It reads the mapping contracts of
[CK.Abstractions](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.Abstractions/Core/README.md#mappings-isinglemappingattribute-imultiplemappingattribute-and-inotmappedattribute)
(`ISingleMappingAttribute`, `IMultipleMappingAttribute` and `INotMappedAttribute`) on the type and inherits from its base type and interfaces:

| `CachedTypeMapping` | |
|---------------------|-|
| `Cardinality` | `None`, `Single` or `Multiple`: declared, or inherited (`Single` when a base is single). A not mapped type carries it for its specializations. |
| `IsNotMapped` | An `INotMappedAttribute` decorates the type itself (never inherited). |
| `IsKey` | An interface or abstract class (not a generic type definition) with a cardinality that is not "not mapped": implementations are mapped to it. |
| `SingleKeys`, `MultipleKeys` | For a concrete class that is not "not mapped": the keys it implements or derives from. |

The first call logs the incoherent declarations and returns false (this is memorized): a type that declares both cardinalities, a
multiple abstraction that specializes a single one, a cardinality declared on a type that is not an interface or an abstract class.
Like the rest of the cache, only the visible types are considered: a non visible interface is not a base.

`TryGetMapping` is the first of the structural traits that report their incoherencies: it is meant to replace the older ones
like `IsTypeDefiner`.

## Configurable types and optionality
`ICachedType.TryGetConfigurableType( monitor, out IConfigurableTypeAttribute? configurable )` computes once whether a type is a
configurable type: the configuration names it (the key of its section) and configures it (see
[CK.Abstractions](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.Abstractions/Configuration/README.md)).
There are two families:
- a **configurable package** (`IConfigurablePackageAttribute`: a feature of a party, a feature of a client, an option) has an
  activation: the configuration also switches it (opt-in, or opt-out);
- a **configurable real object** (`[ConfigurableRealObject]`) and a **configurable singleton** (`[ConfigurableSingleton]`) have none:
  they are dependency-free configuration objects that are their own model.

The attribute is read on the type itself, never inherited: the name is a contract of the configuration. The first call logs the
invalid declarations and returns false (this is memorized): more than one attribute, a configurable package that is not a package
(a concrete `IResourceGroup`), an invalid name (`ICachedType.IsValidConfigurationName`: letters, digits and dots, starting with a
letter). The rules of the two kinds without an activation (their interface, their specializations, their reserved names) are the
ones of `ConfigurableTypes.TryCollect` (CK.Engine.Configuration): they are rules of a type set.

`ICachedType.IsOptional` is the optionality of a package: the closest class (the type or one of its base classes) decorated with
`IOptionalResourceGroupAttribute` has only optional ones. A configurable package is optional when it is opt-in (its `OptOut` is false:
the `IConfigurablePackageAttribute` is an `IOptionalResourceGroupAttribute`): one rule for every package. This optionality lets an
assembly offer more than what an application eventually uses while keeping the unused code out.

Both read the attribute data first (no instantiation): the attributes are instantiated only on the type that declares one.
