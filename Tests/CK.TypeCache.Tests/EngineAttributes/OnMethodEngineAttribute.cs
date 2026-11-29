using CK.Core;
using System;

namespace CK.TypeCache.Tests;

/// <summary>
/// An attribute whose implementation expects a method (<see cref="OnMethodEngineAttributeImpl"/>): it can
/// be written on a class to test the mismatch.
/// </summary>
[AttributeUsage( AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class OnMethodEngineAttribute : EngineAttribute
{
    public OnMethodEngineAttribute()
        : base( "CK.TypeCache.Tests.OnMethodEngineAttributeImpl, CK.TypeCache.Tests" )
    {
    }
}
