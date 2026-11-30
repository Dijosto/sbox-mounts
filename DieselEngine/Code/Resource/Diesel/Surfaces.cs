namespace Diesel;

static class DieselSurfaces
{
	public static Surface Get( string name )
	{
		// A fresh game context may not have loaded any core surfaces yet.
		// Load the base first so inherited response fields resolve immediately.
		var fallback = Surface.FindByName( "default" ) ?? Load( "default" )
			?? throw new InvalidOperationException( "Core default surface is unavailable." );
		return Surface.FindByName( name ) ?? Load( name ) ?? fallback;
	}

	// Core disk GameResources are resolved synchronously by LoadAsync; unlike
	// GameResource.Load, this also reads uncompiled resources not yet cached.
	static Surface Load( string name ) => ResourceLibrary.LoadAsync<Surface>( $"surfaces/{name}.surface" ).GetAwaiter().GetResult();
}
