using CK.Core;
using System;

namespace CK.TypeCache.Tests;

/// <summary>
/// A generic engine attribute: its type name is "GenericEngineAttribute`1", its attribute name is "GenericEngine".
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public class GenericEngineAttribute<T> : EngineAttribute
{
    public GenericEngineAttribute()
        : base( "CK.TypeCache.Tests.GenericEngineAttributeImpl, CK.TypeCache.Tests" )
    {
    }

    public Type Target => typeof( T );
}
