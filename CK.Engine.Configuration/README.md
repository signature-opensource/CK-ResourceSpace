# CK.Engine.Configuration

The configuration of the CKomposable engine, and the App builder model that produces it from a `ckonf.jsonc`. It
depends on no engine: the engine, the builder and the contributors of the packages read it.

## The engine configuration

| Type | Role |
|------|------|
| `EngineConfiguration` | The root: global options (`BasePath`, `GlobalTypes`, `GlobalExcludedTypes`, `ExcludedAssemblies`...), the `Aspects` and the `BinPaths`. Read from and written to XML (a `CKSetup.xml`). `EngineConfiguration.NormalizeConfiguration` checks it. |
| `BinPathConfiguration` | A BinPath: its `Path`, its `Assemblies`, its `Types` and `ExcludedTypes`, its `Packages` and `ExcludedPackages` (the `"*, Assembly"` entries of its types and excluded types), its named `TypeSets`, its aspects. |
| `TypeSetConfiguration` | A named set of types of a BinPath, computed inside its `Parent` set: its roots (`Types`, and its `Assemblies`: the `"*, Assembly"` of its `Types`, that bring the types of the assembly in the spaces of its configurable roots) and its exclusions (`ExcludedTypes`). Its `DeclaredKeys` (`ReadDeclaredKeys`, of its `RootSectionKind`: a client's features and their options) are configurable roots: they never bring a type in the BinPath. |
| `TypeConfiguration`, `TypeConfigurationSet` | A configured type and its kind. |
| `EngineAspectConfiguration`, `BinPathAspectConfiguration`, `MultipleBinPathAspectConfiguration<T>` | The base classes of the aspects' configurations, at the engine level and per BinPath. |

## The App builder model

`AppContextConfiguration` reads the `ckonf.jsonc` of a builder (its Apps, each one an `AppConfiguration`) and the
contributors of the packages (`IAppBuilderContributor`) complete the engine configuration: see
[the App builder model](AppBuilder/README.md).
