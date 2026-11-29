namespace CK.TypeCache.Tests;

/// <summary>
/// The decorated item is typed by a member class of the type cache (not by an ICached interface).
/// </summary>
public sealed class OnMethodEngineAttributeImpl : EngineAttributeImpl<CachedMethod, OnMethodEngineAttribute>
{
}
