using CK.EmbeddedResources;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Core;

sealed partial class CoreCollector : IResPackageDescriptorRegistrar
{
    readonly GlobalTypeCache _typeCache;
    readonly Func<ICachedType, bool>? _allowedTypes;

    // Packages are indexed by their FullName, their ICachedType if package is defined
    // by type and by their Resources Store container.
    // The IResourceContainer key is used by this builder only to check that no resource
    // containers are shared by 2 packages.
    readonly Dictionary<object, ResPackageDescriptor> _packageIndex;
    readonly List<ResPackageDescriptor> _packages;
    // Contains the package initially optional. After the topological
    // sort, they may be no more optional: the TopologicalSorter.Run() 
    // removes the eventually non optional packages from this list.
    readonly List<ResPackageDescriptor> _optionalPackages;
    readonly ResPackageDescriptorContext _packageDescriptorContext;
    // The registered packages (optional or not) that implement the single and multiple mapping keys
    // that are resource groups (see ICachedType.TryGetMapping).
    readonly Dictionary<ICachedType, List<ResPackageDescriptor>> _singleKeyImplementers;
    readonly Dictionary<ICachedType, List<ResPackageDescriptor>> _multipleKeyImplementers;

    // Set by ResSpaceConfiguration.
    internal IResPackageDescriptorResolver? _packageResolver;
    internal bool _revertOrderingNames;

    // The type compatibility rule (the scope of the space): see IResPackageDescriptorResolver.IsCompatible.
    internal bool IsCompatible( ICachedType type ) => _packageResolver == null || _packageResolver.IsCompatible( type );

    // An also registered type is a package relation only when it is a resource group: the other ones are registered for
    // other engines (the targets of the topology attributes are resource groups, see ResPackageRelationReader).
    internal static bool IsResourceGroup( ICachedType type ) => typeof( IResourceGroup ).IsAssignableFrom( type.Type );

    // The allowed types: the other ones don't exist for this space.
    internal bool IsAllowed( ICachedType type ) => _allowedTypes == null || _allowedTypes( type );

    // Gets the type of a type based reference, null for a name or a package descriptor.
    internal ICachedType? GetReferencedType( ResPackageDescriptor.Ref r ) => r._ref switch
    {
        Type t => _typeCache.Get( t ),
        ICachedType c => c,
        _ => null
    };

    // True when the reference is type based and its type is out of the scope of this space.
    internal bool IsOutOfScope( ResPackageDescriptor.Ref r )
    {
        var t = GetReferencedType( r );
        return t != null && !IsCompatible( t );
    }

    int _localPackageCount;
    int _typedPackageCount;
    // Set when a RegisterPackage fails: the registrations are incomplete.
    bool _hasRegistrationError;

    /// <summary>
    /// Gets whether at least one <see cref="RegisterPackage(IActivityMonitor, ICachedType, NormalizedPath, bool?, bool)"/>
    /// failed (the error has been logged).
    /// </summary>
    public bool HasRegistrationError => _hasRegistrationError;

    public CoreCollector( GlobalTypeCache typeCache, Func<ICachedType, bool>? allowedTypes )
    {
        _packageIndex = new Dictionary<object, ResPackageDescriptor>();
        _packages = new List<ResPackageDescriptor>();
        _optionalPackages = new List<ResPackageDescriptor>();
        _singleKeyImplementers = new Dictionary<ICachedType, List<ResPackageDescriptor>>();
        _multipleKeyImplementers = new Dictionary<ICachedType, List<ResPackageDescriptor>>();
        _packageDescriptorContext = new ResPackageDescriptorContext( _packageIndex, typeCache );
        _typeCache = typeCache;
        _allowedTypes = allowedTypes;
    }

    public ResPackageDescriptor? FindByFullName( string fullName ) => _packageIndex.GetValueOrDefault( fullName );

    public ResPackageDescriptor? FindByType( ICachedType type ) => _packageIndex.GetValueOrDefault( type );

    public ResPackageDescriptor? RegisterPackage( IActivityMonitor monitor,
                                                  string fullName,
                                                  NormalizedPath defaultTargetPath,
                                                  IResourceContainer resourceStore,
                                                  IResourceContainer resourceAfterStore,
                                                  bool? isOptional )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( fullName );
        Throw.CheckArgument( resourceStore is not null && resourceStore.IsValid );
        Throw.CheckArgument( resourceAfterStore is not null && resourceStore.IsValid );
        Throw.CheckArgument( resourceStore != resourceAfterStore );
        return OnRegistered( DoRegister( monitor, fullName, null, defaultTargetPath, resourceStore, resourceAfterStore, isOptional ) );
    }

    public ResPackageDescriptor? RegisterPackage( IActivityMonitor monitor,
                                                  ICachedType type,
                                                  NormalizedPath defaultTargetPath,
                                                  bool? isOptional,
                                                  bool ignoreLocal )
    {
        Throw.CheckNotNullArgument( type );
        Throw.CheckArgument( type.EngineUnhandledType == EngineUnhandledType.None );
        Throw.CheckArgument( "Type cache mismatch.", type.TypeCache == TypeCache );
        return OnRegistered( DoRegister( monitor, type, defaultTargetPath, isOptional, ignoreLocal ) );
    }

    ResPackageDescriptor? OnRegistered( ResPackageDescriptor? p )
    {
        if( p == null ) _hasRegistrationError = true;
        return p;
    }

    ResPackageDescriptor? DoRegister( IActivityMonitor monitor,
                                      ICachedType type,
                                      NormalizedPath defaultTargetPath,
                                      bool? isOptional,
                                      bool ignoreLocal )
    {
        if( _packageIndex.TryGetValue( type, out var already ) )
        {
            monitor.Error( $"Duplicate package registration: Type '{type.CSharpName}' is already registered as '{already}'." );
            return null;
        }
        if( _allowedTypes != null && !_allowedTypes.Invoke( type ) )
        {
            monitor.Error( $"Type '{type.CSharpName}' cannot be registered, it doesn't belong to the allowed type set." );
            return null;
        }
        if( !type.TryGetMapping( monitor, out var mapping ) )
        {
            return null;
        }
        if( mapping.IsKey )
        {
            monitor.Error( $"Type '{type.CSharpName}' is an abstraction (it has a {mapping.Cardinality} mapping): it cannot be registered as a package." );
            return null;
        }
        IResourceContainer resourceStore = type.Type.CreateResourcesContainer( monitor, ignoreLocal: ignoreLocal );
        IResourceContainer resourceAfterStore = type.Type.CreateResourcesContainer( monitor, resAfter: true, ignoreLocal: ignoreLocal );
        var p = resourceStore.IsValid && resourceAfterStore.IsValid
                    ? DoRegister( monitor, type.Type.FullName!, type, defaultTargetPath, resourceStore, resourceAfterStore, isOptional )
                    : null;
        if( p != null )
        {
            // The mapping is automatic: the package is an implementation of its keys that are resource groups
            // (the other ones are the concern of other engines).
            var resourceGroup = typeof( IResourceGroup );
            foreach( var k in mapping.SingleKeys )
            {
                if( resourceGroup.IsAssignableFrom( k.Type ) ) AddImplementer( _singleKeyImplementers, k, p );
            }
            foreach( var k in mapping.MultipleKeys )
            {
                if( resourceGroup.IsAssignableFrom( k.Type ) )
                {
                    AddImplementer( _multipleKeyImplementers, k, p );
                    p._multipleKeys ??= new List<ICachedType>();
                    p._multipleKeys.Add( k );
                }
            }
        }
        return p;

        static void AddImplementer( Dictionary<ICachedType, List<ResPackageDescriptor>> index, ICachedType key, ResPackageDescriptor p )
        {
            if( !index.TryGetValue( key, out var list ) )
            {
                list = new List<ResPackageDescriptor>();
                index.Add( key, list );
            }
            list.Add( p );
        }
    }

    ResPackageDescriptor? DoRegister( IActivityMonitor monitor,
                                      string fullName,
                                      ICachedType? type,
                                      NormalizedPath defaultTargetPath,
                                      IResourceContainer resourceStore,
                                      IResourceContainer resourceAfterStore,
                                      bool? isOptional )
    {
        if( _packageIndex.TryGetValue( fullName, out var already ) )
        {
            monitor.Error( $"Duplicate package registration: FullName is already registered as '{already}'." );
            return null;
        }
        if( _packageIndex.TryGetValue( resourceStore, out already ) )
        {
            monitor.Error( $"Package resources mismatch: {resourceStore} cannot be associated to '{fullName}' as it is already associated to '{already}'." );
            return null;
        }
        if( _packageIndex.TryGetValue( resourceAfterStore, out already ) )
        {
            monitor.Error( $"Package resources mismatch: {resourceAfterStore} cannot be associated to '{fullName}' as it is already associated to '{already}'." );
            return null;
        }

        var p = new ResPackageDescriptor( _packageDescriptorContext,
                                          fullName,
                                          type,
                                          defaultTargetPath,
                                          resources: new StoreContainer( _packageDescriptorContext, resourceStore ),
                                          afterResources: new StoreContainer( _packageDescriptorContext, resourceAfterStore ) );
        bool initialized = type != null
                            ? p.InitializeFromType( monitor, isOptional )
                            : p.InitializeFromManifest( monitor, isOptional );
        if( !initialized )
        {
            return null;
        }
        p._initiallyRequired = !p.IsOptional;
        if( p.IsOptional )
        {
            _optionalPackages.Add( p );
        }
        else
        {
            _packages.Add( p );
        }
        // Whether the package is optional or not, we index it.
        // An optional package will be removed if it is still optional after the
        // topological sort (RemoveDefinitelyOptional below).
        if( p.IsLocalPackage )
        {
            ++_localPackageCount;
        }
        _packageIndex.Add( fullName, p );
        _packageIndex.Add( resourceStore, p );
        _packageIndex.Add( resourceAfterStore, p );
        if( type != null )
        {
            ++_typedPackageCount;
            _packageIndex.Add( type, p );
        }
        return p;
    }

    public void RemoveCodeHandledResource( ResPackageDescriptor package, ResourceLocator resource )
    {
        Throw.CheckArgument( "Package/Context mismatch.", package.Context == _packageDescriptorContext );
        Throw.CheckArgument( "Resource/Package mismatch.", resource.Container == package.Resources || resource.Container == package.AfterResources );
        _packageDescriptorContext.RegisterCodeHandledResources( resource );
    }

    public bool RemoveExpectedCodeHandledResource( IActivityMonitor monitor, ResPackageDescriptor package, string resourceName, out ResourceLocator resource )
    {
        Throw.CheckArgument( "Package/Context mismatch.", package.Context == _packageDescriptorContext );
        if( !package.ResourcesInnerContainer.TryGetExpectedResource( monitor,
                                                                       resourceName,
                                                                       out resource,
                                                                       otherContainers: package.AfterResourcesInnerContainer ) )
        {
            return false;
        }
        _packageDescriptorContext.RegisterCodeHandledResources( resource );
        return true;
    }

    public bool RemoveCodeHandledResource( ResPackageDescriptor package, string resourceName, out ResourceLocator resource )
    {
        Throw.CheckArgument( "Package/Context mismatch.", package.Context == _packageDescriptorContext );
        if( package.ResourcesInnerContainer.TryGetResource( resourceName, out resource )
            || package.AfterResourcesInnerContainer.TryGetResource( resourceName, out resource ) )
        {
            _packageDescriptorContext.RegisterCodeHandledResources( resource );
            return true;
        }
        return false;
    }

    public IReadOnlyDictionary<object, ResPackageDescriptor> PackageIndex => _packageIndex;

    public IReadOnlyCollection<ResPackageDescriptor> Packages => _packages;

    internal IReadOnlyDictionary<ICachedType, List<ResPackageDescriptor>> SingleKeyImplementers => _singleKeyImplementers;

    internal IReadOnlyDictionary<ICachedType, List<ResPackageDescriptor>> MultipleKeyImplementers => _multipleKeyImplementers;

    public int LocalPackageCount => _localPackageCount;

    public int TypedPackageCount => _typedPackageCount;

    public int SingleMappingCount => _packageDescriptorContext.SingleMappingCount;

    public GlobalTypeCache TypeCache => _typeCache;

    void RemoveDefinitelyOptional( ResPackageDescriptor p )
    {
        Throw.DebugAssert( p.IsOptional );
        if( p.IsLocalPackage )
        {
            --_localPackageCount;
        }
        _packageIndex.Remove( p.FullName );
        _packageIndex.Remove( p.ResourcesInnerContainer );
        _packageIndex.Remove( p.AfterResourcesInnerContainer );
        if( p.Type != null )
        {
            --_typedPackageCount;
            _packageIndex.Remove( p.Type );
        }
        var mappings = p.SingleMappings;
        if( mappings != null )
        {
            foreach( var m in mappings )
            {
                _packageIndex.Remove( m );
            }
            _packageDescriptorContext.OnSingleMappingsRemoved( mappings.Count );
        }
    }

    bool SetNoMoreOptionalPackage( IActivityMonitor monitor, ResPackageDescriptor p )
    {
        Throw.DebugAssert( p.IsOptional );
        Throw.DebugAssert( !_packages.Contains( p ) );
        p._isOptional = false;
        _packages.Add( p );
        return EnsureAlsoRegistrations( monitor, p );
    }

    public bool Close( IActivityMonitor monitor,
                       out HashSet<ResourceLocator> codeHandledResources,
                       out IReadOnlyList<ResPackageDescriptor> finalOptionalPackages )
    {
        bool success = !_hasRegistrationError;
        if( !success )
        {
            monitor.Error( "At least one package registration failed." );
        }
        else
        {
            // The resolver (that is the compatibility rule) can be set after the registrations:
            // the registered types are checked here.
            success = CheckRegisteredTypesAreCompatible( monitor );
        }
        if( success )
        {
            // First, we must handle the AlsoRegisterTypes of non optional packages
            // that are not already registered.
            // We do this here (in the Close) to let regular registrations "win" over registrations from
            // the AlsoRegisterTypes.
            // A package that this registers (or that is no more optional) is appended to the _packages: the index loop
            // handles its own AlsoRegisterTypes.
            for( int i = 0; i < _packages.Count; i++ )
            {
                success &= EnsureAlsoRegistrations( monitor, _packages[i] );
            }
        }
        if( success )
        {
            success = CheckHostsDontReferenceTheirPlugins( monitor );
        }
        if( success )
        {
            var sorter = new TopologicalSorter( monitor, this );
            success = sorter.Run();
        }
        // Satisfy the out parameters even on failure.
        finalOptionalPackages = _optionalPackages;
        codeHandledResources = _packageDescriptorContext.Close();
        return success;
    }

    bool CheckRegisteredTypesAreCompatible( IActivityMonitor monitor )
    {
        bool success = true;
        foreach( var p in _packages.Concat( _optionalPackages ) )
        {
            if( p.Type != null && !IsCompatible( p.Type ) )
            {
                monitor.Error( $"Type '{p.Type.CSharpName}' is registered but it is not compatible with this space (see IResPackageDescriptorResolver.IsCompatible)." );
                success = false;
            }
        }
        return success;
    }

    // A package that implements a multiple abstraction (a plugin) and requires a package (its host) that references this
    // abstraction by its Children or Requires is a cycle as soon as both are kept: this is detected here, regardless of
    // the selection (optional packages included).
    bool CheckHostsDontReferenceTheirPlugins( IActivityMonitor monitor )
    {
        bool success = true;
        foreach( var p in _packages.Concat( _optionalPackages ) )
        {
            if( p._multipleKeys == null || p._requires == null ) continue;
            foreach( var r in p._requires )
            {
                var host = FindRegistered( r );
                if( host == null || host == p ) continue;
                foreach( var key in p._multipleKeys )
                {
                    // A reference to an incompatible abstraction is ignored by the sort: it cannot be a cycle.
                    if( !IsCompatible( key ) ) continue;
                    var rel = References( host._children, key )
                                ? "Children"
                                : References( host._requires, key )
                                    ? "Requires"
                                    : null;
                    if( rel != null )
                    {
                        monitor.Error( $"""
                            '{p}' requires '{host}' that references '{key.CSharpName}' (in its {rel}), a multiple abstraction that '{p}' implements.
                            A plugin requires its host: the host must not reference its plugins' abstraction (a later package can).
                            """ );
                        success = false;
                    }
                }
            }
        }
        return success;

        ResPackageDescriptor? FindRegistered( ResPackageDescriptor.Ref r ) => r._ref switch
        {
            ResPackageDescriptor d => d,
            Type t => _packageIndex.GetValueOrDefault( _typeCache.Get( t ) ),
            object o => _packageIndex.GetValueOrDefault( o ),
            _ => null
        };

        static bool References( List<ResPackageDescriptor.Ref>? refs, ICachedType key )
        {
            if( refs != null )
            {
                foreach( var r in refs )
                {
                    if( r._ref is Type t ? t == key.Type : r._ref == key ) return true;
                }
            }
            return false;
        }
    }

    bool EnsureAlsoRegistrations( IActivityMonitor monitor, ResPackageDescriptor p )
    {
        Throw.DebugAssert( !p.IsOptional );
        // Skips manifest based packages. We will see if manifests also define "also register types"
        // when we actually support manifests. 
        bool success = true;
        if( p.Type != null )
        {
            foreach( var also in p.Type.AlsoRegisterTypes )
            {
                // A type that is not a resource group is registered for other engines (it is not a package), and an
                // incompatible type concerns another space.
                if( !IsResourceGroup( also ) || !IsCompatible( also ) ) continue;
                if( _packageIndex.TryGetValue( also, out var already ) )
                {
                    // If the also registered package is optional, it is no more optional.
                    if( already.IsOptional )
                    {
                        success &= SetNoMoreOptionalPackage( monitor, already );
                        monitor.Debug( $"{(already.IsGroup ? "Group" : "Package")} '{also}' is no more optional because of [AlsoRegisterType<{also.Name}>] on '{p.Type}'." );
                    }
                }
                else
                {
                    // The also registered type is not yet known: we must register it.
                    monitor.Debug( $"Also registering '{also}' because of [AlsoRegisterType<{also.Name}>] on '{p.Type}'." );
                    success &= this.RegisterPackage( monitor, also, isOptional: false ) != null;
                }
            }
            // An optional also type is registered with its own optionality and is never promoted by this reference: an
            // opt-in type stays optional until something requires it.
            foreach( var also in p.Type.OptionalAlsoRegisterTypes )
            {
                if( !IsResourceGroup( also ) || !IsCompatible( also ) || _packageIndex.ContainsKey( also ) ) continue;
                monitor.Debug( $"Also registering '{also}' with its own optionality because of [OptionalAlsoRegisterType<{also.Name}>] on '{p.Type}'." );
                success &= this.RegisterPackage( monitor, also, isOptional: null ) != null;
            }
        }
        return success;
    }
}
