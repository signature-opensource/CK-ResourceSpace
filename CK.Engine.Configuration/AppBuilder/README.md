# The App builder model

**An AppContext** is what one engine run builds: its Apps (each one a process, a party) and the configurable real
objects that they share (one database server). **Its Builder**, the "{Name}.Builder" project, manages it: it runs the
engine on it. `AppContextConfiguration` reads the `ckonf.jsonc` of a Builder, creates the `EngineConfiguration` (a
BinPath per App) and writes the projections (the `appsettings.json` of the hosts). When the repository has a central
configuration (`CentralConfiguration`, see [below](#the-central-configuration)), the `ckonf.jsonc` of each Builder is
itself a projection of its AppContext.

## `ckonf.jsonc`: the configuration of the AppContext

When the "{Name}.Builder" project has a `ckonf.jsonc`, it is the configuration of its AppContext: its App (or its Apps)
with the configuration of its host, and its configurable real objects. An AppContext usually has one App:

> The file name is `CKonfFile.FileName` (CK.Packaging.Abstractions, shared with CKli): the central file, the ones of the
> deployments and the generated ones of the Builders. `ckonf.json`, its former name, is read when a folder has no
> `ckonf.jsonc`; both in the same folder is an error. A generated file is always written as `ckonf.jsonc` (the former one
> is deleted).

```jsonc
{
  // A configurable real object, by its name: the external world that the Apps share.
  "SqlServer": { "DefaultDatabaseConnectionString": "Server=.;Database=MyDB;Integrated Security=True" },
  "App": {
    // Optional: the party of the AppContext ("Front.Builder" builds the App "$Front").
    "Name": "$Front",
    // A configurable singleton of this App, by its name.
    "Globalization": { "ActiveCultures": "fr, en" },
    // The identity of the App: a configurable singleton too (CK.AppIdentity).
    "AppIdentity": { "FullName": "Sample/Auth3/$Front/#Dev", "Local": { ... } },
    "CK-Monitoring": { ... }
  }
}
```

An AppContext of several Apps (they share its real objects: one database) keys them by their name:

```jsonc
{
  "SqlServer": { ... },
  "Apps": {
    "$Back1": {
      "Types": [ "CK.Core.IActivityMonitor, CK.ActivityMonitor" ],
      "AppIdentity": { "FullName": "Sample/MultiBinPath/$Back1/#Dev" }
    },
    "$Back2": { ... }
  }
}
```

- **`"App"` XOR `"Apps"`:** one of them, not both. The names are unique (case insensitive). An App of `"Apps"` has no
  `"Name"` (its key is its name): a deployment overlay, a merge patch, changes one App and keeps the others.
- **The name of an App is its party name:** `"$Back1"`, possibly after the segments of its domain relative to the domain
  of the solution (`"Customers.$Acme"`). The single App is, by default, the AppContext name with a `$` before its last segment
  (`"Worker"` has the App `"$Worker"`, `"CK.Ng.Admin.Sample"` the App `"CK.Ng.Admin.$Sample"`: its projects are
  `CK.Ng.Admin.Sample.App` and `.Host`).
- **An App is a process:** the App "$Back1" is the "../Back1.App" project (its code; its bin folder is the one of the
  Builder: `bin/{Configuration}/{TargetFramework}`; its engine BinPath is named after it: "Back1") and the
  "../Back1.Host" project (its host, the `ProjectPath` of its engine BinPath). `"AppProject"` and `"HostProject"`
  (relative to the `ckonf.jsonc` folder) depart from this convention: the projection of a central configuration always
  writes them. A path that leaves the solution's folder is an error.
- **The compile time keys of an App:** `Name`, `Types` (single types: their assembly qualified names), `ExcludedTypes`
  (a package or a type), `CompileOption`, `GenerateSourceFiles`, `AppProject` and `HostProject`. With the keys of a fleet (`InstanceCount`, `Instances`, `MaxInstanceCount`), they are the
  structural keys of an App (`AppContextConfiguration.AppStructuralKeys`). The other keys are the configuration of the
  host.
- **The packages of an App are the references of its App project:** its `PackageReference`s and `ProjectReference`s
  are its heads, the packages that they bring (their NuGet dependencies) are in too. The engine BinPath of the App
  discovers its folder: its set is every Model assembly there, minus its `"ExcludedTypes"` (a package `"*, Assembly"`
  cuts the Models that only it brings, or a single type), plus the single types of its `"Types"`. Excluding a head
  that nothing else brings is a warning: remove its reference instead. A package
  (`"*, Assembly"`) in the `"Types"` of an App is an error: it is a reference of its App project. `"Assemblies"` and
  `"DiscoverAssembliesFromPath"`, the keys of a "CKSetup.xml" BinPath, are an error in an App
  (`AppContextConfiguration.RetiredAppKeys`).
- **The configurable singletons of an App** (an `IConfigurableSingletonAutoService` that names its section with
  `[ConfigurableSingleton( "X" )]`: a singleton auto service that is its own configuration model) are root keys of the
  App: `"X": { ... }` is written as is in the host's `appsettings.json`, so that a value has one path, `"X:Y"`, in the
  `ckonf.jsonc` and at run time. A singleton has no activation: it is enabled when its type is in the set of the App,
  with its defaults when it has no section; `"X": false` is an error (`ConfigurableTypePresence.CheckWithoutActivation`,
  the same rule for a configurable real object). The `[Compile]` values of its model are burnt by the Builder (never
  projected); its engine side, if any, reads them in the engine run (`AppGenContext.TryReadConfiguration`).
- **The configurable real objects of the AppContext** (an `IConfigurableRealObject` that names its section with
  `[ConfigurableRealObject( "X" )]`: a real object that is its own configuration model) are the root keys of the
  AppContext that are not structural (`AppContextConfiguration.StructuralKeys`: `"App"`, `"Apps"`, `"RootPath"`,
  `"$schema"`): they
  model the external world that its Apps share (a database server). The Builder projects `"X"` at the root of each App
  whose type set holds the real object (`AppContextConfiguration.ProjectRealObjects`), with the keys of the most
  specialized type of that App only and with the `"$LOCK"` of the section: it is then a root key of the App (its
  locks, its Compile values and its secrets are handled like any other value), written at the same path in the host's
  `appsettings.json`. An App without the real object receives nothing; a key of an App named like a real object that it
  holds is an error, and so is a root key of the AppContext that is not a real object of one of its Apps (nothing at
  this root is read by a host).
- **One collector, one set of names:** `ConfigurableTypes.TryCollect` finds the configurable real objects and the
  configurable singletons of a type set and checks their rules (the attribute goes with its interface; a
  specialization keeps the name of its base, the most specialized type is the model: concrete, with a public
  parameterless constructor): the Builder, the engine and the tools share it. A name is an identifier
  (`ConfigurableTypes.IsValidName`), unique among both kinds (they share the root of the host's configuration), and
  it is not a structural key nor a key that the host itself reads (`AppContextConfiguration.HostKeys`: `"Secrets"`,
  `"Instance"`).
- **The other root keys of an App are the ones of its host:** the Builder judges only what it owns (the structural
  keys, the sections of the configurable types of the App, what its contributors handle). Any other root key
  (`"Logging"`, `"CK-Monitoring"`, a section that a library of the host reads) is projected as it is, without an
  error nor a warning: the Builder can't see what the host reads. The host's `architecture.md` lists them ("The other
  root keys"): a misspelled section of a singleton appears there.
- **An empty section of a configurable type is not projected:** it has no activation, so `"X": {}`, `"X": true` and a
  section that the burnt values empty say nothing (in the section, an object emptied by a burnt value goes with it).
- **The keys are case insensitive** (it is a configuration): a duplicate key (`Local` and `local`) is an error. The
  order of the Apps means nothing: the engine receives them sorted by name.
- **The host's `appsettings.json` is a projection of its App, its run time keys only:** its content without the
  compile time keys (the ones above, and the ones the contributors declare: `AppConfiguration.AddCompileKey` and the
  burnt `AppConfiguration.AddCompileValue`), and the values that the contributors project in the root sections of the
  host (`AppConfiguration.ProjectValue`). It is
  generated (its first line says so) and written only when it changes: edit the `ckonf.jsonc`, not the projection.
- **The host's `architecture.md` describes the App from its content,** with its compile time choices: its projects,
  its type set, its configurable types by package, then the sections that the contributors add
  (`AppConfiguration.AddArchitecture( title, markdown )`: the party, its features, its clients, the real objects), the
  sections of the engines (what the engine run computed: the Cris commands and their handlers) and the root keys that
  nothing of the App owns. It is
  generated next to the `appsettings.json` (written only when it changes, never a secret value): commit it, like the
  projection. `WriteProjections` writes the `appsettings.json` before the engine run, `WriteArchitecture` writes the
  `architecture.md` after it (a failed run writes no `architecture.md`: the last one stays). A deployment's generated Builder writes the one of the deployed host, with a "The deployment" section
  (the facts of its manifest: the deployment, its publication, the names of its secrets, its values per deployment, its
  instances); CK.AppDeployment publishes it with the host.
- **A `CKSetup.xml` may complete it** with the engine aspects that are not deduced yet and the global options of the engine,
  but no BinPath.
- **The engine receives it:** `AppContextConfiguration.Configuration` is the root section of the `ckonf.jsonc` as the
  Builder read it (its `"$LOCK"` removed), given to the engine run. Each App of the run finds its section in it by the
  name of its BinPath (`AppContextConfiguration.FindAppSection`): `"App"` for the single App, otherwise the App of
  `"Apps"` whose `.App` project names the BinPath (`AppContextConfiguration.GetBinPathName`).

## The central configuration

A solution of several AppContexts (several parties) may describe them once: an optional `ckonf.jsonc` at the root of
the repository (its git root, next to `#Dev`), read by `CentralConfiguration`. The `ckonf.jsonc` of each Builder is then
generated from its AppContext (its first line says so, it is written only when it changes): edit the central file, not
the projection.

```jsonc
{
  // The domain of the solution: the domain of its parties, and the prefix of the projects of its Apps ("Auth3").
  "Domain": "Sample/Auth3",
  "GlobalDomainPrefix": "Sample",
  // The defaults of every App: merged in each App, the App wins (the objects are merged).
  "Defaults": { "App": { "Logging": { "LogLevel": { "Default": "Warning" } } } },
  // The AppContexts, keyed by their name.
  "AppContexts": {
    // The Builder "PrimaryServer/PrimaryServer.Builder"; the Apps "PrimaryServer/Auth3.Auth3.App" (and ".Host") and
    // "PrimaryServer/Auth3.Jobs.App".
    "PrimaryServer": {
      "RootPath": "PrimaryServer",
      "SqlServer": { ... },
      "Apps": { "$Auth3": { "AppIdentity": { ... } }, "$Jobs": { "AppIdentity": { ... } } }
    },
    // The Builder "Front/Front.Builder"; its single App "$Front" is "Front/Auth3.Front.App".
    "Front": { "RootPath": "Front", "App": { "AppIdentity": { ... } } }
  },
  // A root key claimed by a contributor (the AppIdentity one: the environment of the Apps).
  "Environment": "#Dev"
}
```

- **`"Defaults:App"`** is merged in each App when its AppContext is projected: the App wins, the objects are merged
  (in a `"$LOCK"`, the lowest level wins). A section of it that is sealed (`"SealedSection": true`, the rule of
  CK.ConfigurationReader) can't be redefined by an App: a value or a non empty section at its path is an error. Its
  seal is not projected (the App is the own section of its readings: a seal there would seal nothing); the seals of a
  `"Defaults"` below it (`"AppIdentity": { "Defaults": ... }`) are, the reader applies them. `"Defaults:App"` itself
  can't be sealed (every App is a nearer level of it).
- **An AppContext is keyed by its name:** letters, digits, `_`, `-` and `.` (no `$`: it is not a party), unique in the
  solution. Its entry is its `ckonf.jsonc` (`"App"` or `"Apps"`, its configurable real objects) and its optional
  `"RootPath"` (in the `ckonf.jsonc` of a Builder, `"RootPath"` is an error).
- **`"RootPath"`** (empty by default: the root of the repository) is the folder of its projects, relative to the root,
  downward only (`..` is an error): its Builder is `{RootPath}/{Name}.Builder`, its Apps are
  `{RootPath}/{RelativeDomain}.{App name without '$'}.App` and `.Host` (`"AppProject"` and `"HostProject"` depart from
  this convention, relative to the `RootPath`). It is not projected.
- **The domain of the solution** (`"Domain"`, `"GlobalDomainPrefix"`: `CentralConfiguration.Domain` and
  `RelativeDomain`) names the projects of the Apps: the domain without its global prefix, `/` mapped to `.` ("Auth3"):
  an assembly name is global, it carries the identity of the solution. Without domain, the projects are named after
  the App alone. The names of the Apps are unique in the whole solution.
- **The other root keys belong to the contributors:** the engine of a contributor declares the keys it handles
  (`[assembly: CentralConfigurationKey( "Environment" )]`, with the patterns of its values per deployment in
  `PerDeployment`, relative to the key; claimed before its
  contributors project; `CentralProjectionContext.ClaimKey` for a key that only its code knows) and its contributors
  complete the Apps of the AppContext being projected (`IAppBuilderContributor.ProjectFromCentral`). A root key that no
  contributor claims is an error, except `"$schema"` and `"$configurator"` (`CentralConfiguration.ConfiguratorKey`: the
  source of the configurator's catalog, ignored by the Builders). The meaning of what they project is checked by the
  Builder that reads its projection, as for a hand written `ckonf.jsonc`.
- **`CentralConfiguration.Project` computes a projection without writing it:** the content of the `ckonf.jsonc` of the
  Builder, for the tools that configure an App as the build does without running it (the configurator's worker).
- **A Builder of the repository whose AppContext is not in `"AppContexts"` is an error** when the repository has a
  central configuration.

### The deployments

The central configuration is the development one (`#Dev`). The other deployments of the solution are in its
`Deployment` folder, next to it (`CentralDeployment`): a folder whose name starts with `#` is a deployment, its
environment, and the folders above it are its domain.

```
Deployment/
  #Production/ckonf.jsonc            the central domain, in "#Production"
  #Staging/ckonf.jsonc               { "$BASE": "#Production", ... }
  Paris/Shop/#Production/ckonf.jsonc the domain "Paris/Shop"
  GenerateAssets.cs, Assets/...     regular folders and files: ignored
```

- **Its name is its path** (`#Production`, `Paris/Shop/#Staging`). Its `Domain` and `Environment` come from it: writing them
  is an error (and writing `GlobalDomainPrefix`, which names the projects of the solution), and so are a `#Dev` folder and a path that spells the central domain (it is `Deployment/#X`). A folder
  whose name starts with `.`, `Deployment/Assets`, and a folder without a `#` folder below it are ignored.
- **Its `ckonf.jsonc` is an overlay** (JSON Merge Patch, RFC 7396, case insensitive): an object merges, `null` removes, any
  other value (an array included) replaces. It overlays the central configuration, or the deployment that its
  `"$BASE"` names. The structure can change (a removed party, another feature): the merged configuration is checked like
  the central one.
- **Every Builder run writes its merged configuration**, `ckonf.merged.json`, next to it, when it changes (its first line
  lists its sources).
- **A value "per deployment"** (an address, a public URL) must be written by the deployment itself, in its own overlay
  (`null` counts): inherited from the central configuration or from its base, it is a build error. They are declared:
  - by the configuration: `"$PER_DEPLOYMENT": [ "Demo", "AppIdentity:Remotes:*:KeyManagement:AutoTrustKey" ]` on any object of the
    central configuration or of an overlay (the patterns are relative to the object; the markers are removed when the
    file is read, they are never projected);
  - by the code: a `[ConfigurationPerDeployment]` property of a configuration model (wherever the model is read: in
    the anchors of its kind for a model that a contributor resolves, `IAppBuilderContributor.ResolveModel`; the `Urls`
    of HttpEndpoint, the `ListeningAddress` of Transport and the `Address` of a remote are such properties);
    `[ConfigurationPerDeployment( "Kind:Path" )]` on a configurable type (built like a `[ConfigurationLock]`
    path); `[assembly: ConfigurationPerDeployment( "Kind:Path" )]` on the assembly of a contributor for a property
    of the anchors of a kind (in each anchor of the kind and its fallbacks; `AppConfiguration.AddPerDeploymentPartyKey`
    when only the code knows it); `AppConfiguration.AddPerDeploymentKey( path )` for a reader of an App; the
    `PerDeployment` of an `[assembly: CentralConfigurationKey]` (or `CentralProjectionContext.AddPerDeploymentKey`) for a
    contributor's central keys;
  - by the Builder: the size of a fleet (`"InstanceCount"`, `"Instances"`, `"MaxInstanceCount"` of an App that is a
    template).

  A value of an App is the one of its entry in `"AppContexts"`, otherwise the one of `"Defaults:App"`: the deployment
  writes the one it uses. `CentralDeployment.CheckPerDeployment` checks them (the Builder runs it for its own Apps); the rule is
  `CentralDeployment.FindInheritedValues` (data, no file: the configurator checks the documents it edits with it, like
  `DiscoverFolders` and `ValidateName` for the folders and the names of the deployments).
- **The settings of a deployment** that are not configuration are its `"Deployment"` key (`CentralDeploymentSettings`;
  in the central configuration, the defaults of every deployment, merged like the rest): `"AppContexts"` (the names of
  the AppContexts to deploy, all by default), `"SingleZipAsset"` (one asset for the deployment instead of one per App), `"Publish"` (the MSBuild properties of the publication of every host, applied as-is:
  `{ "RuntimeIdentifier": "linux-x64", "SelfContained": true, "PublishSingleFile": true }`) and `"Apps"` (the ones of an
  App by its name, over them: `"Apps": { "$Worker": { "Publish": { "PublishSingleFile": "" } } }`, an empty value resets a
  property). They are not modeled: only their shape is checked (`CentralDeploymentSettings.GetPublishProperties`).
  An App's entry also lists the packages that the deployment adds to it, by their identifiers:
  `"Apps": { "$Configurator": { "Packages": [ "CK.Ng.AppHost.DesktopNgApp" ] } }` (`CentralDeploymentSettings.GetPackages`).
  A version is refused: the version of an added package is the one of the World. What an added package does is its own
  business (its types, its aspects, its MSBuild files): the settings know nothing about it.
- **The build of a deployment** (CK.AppDeployment) runs, for each deployed AppContext, a Builder generated for it: its
  folder has a `ckonf.deployment.json` (`{ "Deployment": "#Production", "AppContext": "Front" }`,
  `CentralDeployment.WriteBuilderFile`), and its `ckonf.jsonc` is the projection of the AppContext in the merged
  configuration (`CentralDeployment.WriteBuilderProjection`): the `"AppProject"` of each App is the original `.App`
  project, or, when the deployment adds packages to the App, its wrapper project (`CentralDeployment.GetAppProjectFolder`:
  next to the generated Builder, named like the original, it references the original `.App` project and the added
  packages, so that the BinPath of the App has both); its `"HostProject"` is the copy of the original host next to the
  generated Builder (named like it). Its `AppBuilderContext.Deployment` is the deployment (the build of a deployment
  never touches a database); it reads only the secrets of the Compile level, burnt, from the folder named by
  `CK_SECRETS_DIRECTORY` (see "The secrets"). It writes the manifest of each host,
  `$StObjGen/Deployment.manifest` (`AppContextConfiguration.WriteDeploymentManifests`; CK.AppDeployment adds it to the
  file that the publication writes next to the executable): the full name, the deployment and its bases, the
  publication properties of the host, the names of the secrets the host needs ("Secrets") and of the optional ones ("OptionalSecrets"), its values per deployment; for a fleet, its instances (each configured one with
  its full name, its start arguments `--Instance=Name` and its values per deployment resolved, and the indexes of the
  dynamic ones of an Opened fleet). The asset name of a deployment
  (`CentralDeployment.AssetName`) drops the `#` and maps `/` to `.`: `Production`, `Paris.Shop.Staging`; the asset
  folder of an App (`CentralDeployment.GetAssetFolder`, named after its projects) is `Production-Auth3.Front` (one asset per App, the default) or
  `Production/Auth3.Front` (`"SingleZipAsset": true`). Where the build of a deployment generates (CK.AppDeployment), so
  that a tool reads what it wrote (the configurator reads the `architecture.json` of a generated host):
  `CentralDeployment.GetWorkFolder` (`Deployment/.build/{AssetName}`), `GetGeneratedBuilderFolder` (the path of the
  original Builder in it) and `GetGeneratedHostFolder` (next to it, named like the original `.Host` folder).

## The configuration levels and `"$LOCK"`

A value is set at one of three levels (`ConfigurationLevel`): `Compile` (fixed by the build), `Init` (read when the
application starts) or `Run` (changed while it runs). A level is a capability of the code that reads the value: the
engine inputs (the compile keys) are `Compile`, the sections that the code reads at start (declared by the
contributors) are `Init`. The configuration can only lower it:

```jsonc
"App": {
  "AppIdentity": {
    "Remotes": { ... },
    // The patterns are relative to the object that holds the "$LOCK": ':' paths, where a whole segment "*" is any member
    // of an object and "[*]" any item of an array. An index ("Urls:0") is refused: it is not an identity.
    "$LOCK": { "Remotes:*:Address": "Compile" },
    "Defaults": { "$LOCK": { "KeyManagement:AutoTrustKey": "Compile" } }
  }
}
```

- **A `"$LOCK"` is a build input:** the Builder removes them before anything reads the configuration, they are never
  projected. In the central `ckonf.jsonc`, `Defaults:App` can hold one for every App (the lowest level wins).
- **A value restricted to `Compile` is burnt:** it is not written in the host's `appsettings.json`, it goes to the
  `CompiledValues` of the App's BinPath and the generated code gives it to the host after its other configuration
  sources (nothing outside the build can change it). A literal pattern that matches no value burns its absence. The
  `CompiledLocks` are the patterns of the host's configuration that the deployed configuration can't extend.
- **The anchors** (`AppConfiguration.DeclareSectionKinds`): a section of a kind ("Party", "Remote", "OpenedRemoteTemplate"...)
  whose values may come from fallbacks (the "Defaults" above a party). A `"$LOCK"` in an anchor, or in one of its
  fallbacks, locks the value of each anchor at its own path: its own value, otherwise the one of its first fallback.
- **The section kinds are declared:** a contributor declares all the kinds it knows (`IAppBuilderContributor.SectionKinds`,
  declared in every App by the Builder: `AppConfiguration.DeclareKnownSectionKinds`), even the ones that an App has no anchor
  of; the kinds of the declared anchors are known too (`AppConfiguration.SectionKinds`). A restriction by kind (a lock,
  a value per deployment, a secret of a model) that names an unknown kind is an error: it would apply to nothing,
  silently (a typo).
- **The restrictions of the packages:** `[ConfigurationLock( "OpenedRemoteTemplate:AutoTrustKey", ConfigurationLevel.Compile, Value = "Never" )]`
  on a configurable type: the first segment is a kind of anchor, the rest is relative to the type's section. The section
  of a type is its configurable name (a feature in a party) unless a contributor resolves it
  (`IAppBuilderContributor.ResolveSections`): an option is in the section of its owner, in each concrete owner of the App
  (the AppIdentity contributor resolves the options of the features and of the client features, the clients are the
  "Client" anchors). With a `Value`, another configured value is an error and an absent one is burnt with it.
- **A `"$LOCK"` of a configurable real object** (in its section, or at the root of the AppContext with a pattern that
  starts with its name: `"$LOCK": { "SqlServer:DefaultDatabaseConnectionString": "Compile" }`) locks its values in
  each App that receives them (`AppContextConfiguration.RealObjectLocks`, projected by
  `AppContextConfiguration.ProjectRealObjects`); one that locks a real object that no App holds is an error.
- **The errors:** an invalid level or pattern, a value that no code declares, a level above the capability of the code.

The Builder applies them (`AppContextConfiguration.ApplyLocks`) once the contributors have contributed.

## The secrets

A secret is never written in a configuration file: its place holds a **handle**, the name of the secret
(`ConfigurationSecret`, CK.Abstractions), that the host resolves when it starts:

```jsonc
"Oidc": { "Schemes": { "Google": { "ClientId": "...", "ClientSecret": { "$SECRET": "Google:ClientSecret" } } } }
```

- **A handle is a value like another one:** in the flattened configuration it is the key `"<path>:$SECRET"` whose value
  is the name. It is projected as is in the host's `appsettings.json`.
- **The automatic name**, `{ "$SECRET": "(auto)" }`, is resolved when the central configuration is projected in the
  `ckonf.jsonc` of a Builder (`CentralConfiguration.WriteProjection`): the environment ("Dev" for the development, the
  one of a deployment), the domain, then the path where the handle is written without "AppContexts"
  (`ConfigurationSecret.TryGetAutomaticName`: `Dev:Sample:Auth3:Control:SqlServer:Databases:histoDB:ConnectionString`);
  a handle of `"Defaults:App"` has one name for all the Apps (`Dev:Sample:Auth3:Defaults:App:...`). A chosen name shares
  a secret. An automatic name in the `ckonf.jsonc` of a Builder without central configuration is an error.
- **A secret of the Compile level** (a `[Compile]` property of a model, a `"$LOCK"` to `Compile` on the value) is
  resolved by the build and **its value is burnt in the binary** (`BinPathConfiguration.CompiledValues`, at the path of
  the value), never its handle: whoever has the binary has the secret, changing it needs a build (a warning says so).
  Its handle is neither projected nor in the manifest of a deployment (`AppConfiguration.BurntHandles`). The secrets
  come from `BuildSecrets`: the `#Dev/Secrets.json` file for the development build, the folder named by the
  `CK_SECRETS_DIRECTORY` environment variable for the build of a deployment (a file per secret, `__` separating the
  segments of its name: `ConfigurationSecret.TryReadDirectory`, the format of the host). A missing secret is an error,
  a missing optional one leaves its path absent, a name with the placeholders of a fleet is an error (the build is the
  one of all its instances).
- **A development default** (`{ "$SECRET": "Duende:ClientSecret", "$DEV_DEFAULT": "secret" }`) is a known, risk-free
  value that the development uses when no source gives the secret: a fresh clone runs without its `#Dev/Secrets.json`.
  It has the lowest priority, and it is used where `#Dev/Secrets.json` is read only: the development build (a secret of
  the Compile level burns it, an info says so; the build-time reading of a configurable real object) and the development
  host (it is projected with its handle). The build of a deployment never uses it (the secret stays required, it is in
  the manifest) and removes it from the `appsettings.json` it writes (`WriteProjections( monitor, isDeployment: true )`):
  the merge patch of an overlay keeps it otherwise. It is in clear in a committed file: never a real secret.
- **A name** is made of segments separated by `:` made of letters, digits, `_` and `-` (`Duende:ClientSecret`); the
  handle is the only key of its object, with its optional `"$DEV_DEFAULT"` (a value). Anything else is an error. The handles of a fleet App may use its placeholders
  (`{ "$SECRET": "Worker:{Name}:Key" }`: a secret per instance, resolved with the instance at start): the name of each
  instance is checked; a secret that the build itself needs (the build-time reading of a configurable real object by the
  engine) has no placeholder.
- **The value** is the configuration key `Secrets:<Name>` of the host: see CK.AppHost. In development, the solution's
  `#Dev/Secrets.json` holds them (its root is the content of the `Secrets` section: `{ "Google": { "ClientSecret": "..." } }`).
- **The code declares what is a secret:** a `ConfigurationSecretValue` property of a configuration model (the type
  says it, wherever the model is read: the sections of the configurable real objects and singletons, the anchors of
  its kind for a model that a contributor resolves, `IAppBuilderContributor.ResolveModel`),
  `AppConfiguration.AddSecretKey( path, isOptional, devDefault )` for a reader that reads its keys by hand. A plain value
  where a secret is declared is an error, without fallback: a known, risk-free value (a test secret, an Integrated
  Security connection string) is the development default of a handle.
- **The code says the rest** (`AppContextConfiguration.ApplySecretDeclarations`, once the secrets are checked): the handle
  of a nullable property is written as an optional one, the others as required ones; in the development, a handle
  without development default receives the template of its property (`[ConfigurationDevDefault]`, its `{Domain}`,
  `{AppContext}`, `{App}` and `{Entry}` expanded; the placeholders of an instance only in a fleet App). The sections of the
  configurable real objects are changed at the root of the AppContext too, for the engine.
- **An engine that needs the value at build time** (the setup of a development database) reads the whole model of a
  configurable real object in the engine run (`GenContext.TryReadBuildConfiguration`, CK.Engine.Core): a burnt secret
  comes from the `CompiledValues`, another one from the `#Dev/Secrets.json` file
  (`AppContextConfiguration.TryLoadDevSecrets`) in a development build, and is an error in the build of a deployment. The
  value is never projected.
- **An optional handle**, `{ "$SECRET?": "<Name>" }`, names a secret that may be missing: the host then leaves its path
  absent, as if nothing were configured there (a one-time enlistment ticket, a feature activated by its secret). The
  code, not the configuration, chooses it: the Builder writes it for a nullable property, and the central configuration
  of a solution that writes one is an error. The rules of a handle apply (`"<path>:$SECRET?"` in the flattened
  configuration, projected as is; at the Compile level, a missing secret leaves its path absent).

The Builder checks them (`AppContextConfiguration.CheckSecrets`) with the restrictions.

## The contributors' contract

The engines deduce the engine configuration from the `ckonf.jsonc`: they declare an `IAppBuilderContributor` with
`[assembly: AppBuilderContributor( typeof( MyContributor ) )]`.

- `IAppBuilderContributor.ProjectFromCentral( monitor, context )` is called first, when the repository has a central
  configuration: the `CentralProjectionContext` gives the `CentralConfiguration` (its `Configuration` section, its
  `Domain`, its `AppContexts` and their `Apps`) and the Apps of the AppContext being projected, whose JSON (`CentralProjectedApp.Node`) the
  contributor completes. Does nothing by default.

Then it receives an `AppBuilderContext`:

- `IAppBuilderContributor.Contribute( monitor, context )` reads the `context.Apps` (an `AppConfiguration`: its name,
  its projects, its `Configuration` section with its projected real objects, its engine `BinPathConfiguration`), and
  completes the `context.EngineConfiguration` (what it deduces from the Apps).
  - `AppConfiguration.ConfigurableTypeKeys` are the root keys that are the sections of the configurable types of the
    App (the Builder declares them): a section that a contributor projects can't be named like one of them.
  - `AppConfiguration.AddCompileKey( path )` keeps a key out of the projection (what only the build reads: a type set).
  - `AppConfiguration.AddCompileValue( path )` declares a `[Compile]` value of a model: kept out of the projection and
    burnt (`BinPathConfiguration.CompiledValues`, a secret by its value): the run time reads it from the generated code.
  - `AppConfiguration.AddDeclarationKey( path )` keeps a declaration: a section (a feature of a client) that the
    projection empties (all its keys are compile time keys) is written as `true`.
  - `BinPathConfiguration.AddTypeSet( set )` adds a named type set to the BinPath of the App (a client's: see
    `TypeSetConfiguration`): a subset of its types, computed at the start of the build.
  - `AppConfiguration.DeclareInitSection( path )` declares a section read at start: a `"$LOCK"` can restrict it.
  - `AppConfiguration.DeclareSectionKinds( path, kinds, fallbacks )` declares an anchor (see above).
- `IAppBuilderContributor.SectionKinds` are all the section kinds that the contributor declares (see above).
- `IAppBuilderContributor.ResolveSections( type, appTypes )` gives the sections of a configurable type in an anchor,
  `IAppBuilderContributor.ResolveModel( type )` its configuration model and the kind of its anchors: the Builder
  declares the secrets and the values per deployment of the model there.
- `IAppBuilderContributor.OnContributed( monitor, context )` is called once all of them have contributed: a
  contributor can check what the others did.

The Builder that finds the contributors and runs them is a consumer of this model (for how it runs them, see [CK.AppBuilder](https://github.com/signature-opensource/CK-AppBuilder/blob/stable/CK.AppBuilder/README.md)).
