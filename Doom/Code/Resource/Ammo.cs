namespace Doom;

internal sealed class AmmoLoader( string title, int capacity ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = capacity };
}

internal sealed record AmmoPool( string Name, string Title, int Capacity, int Clip, string Directory = "ammo" )
{
	internal string Path => $"{Directory}/{Name}.ammo";
}

internal static class AmmoPools
{
	internal static readonly AmmoPool[] Defaults =
		[new( "bullets", "Bullets", 200, 10 ), new( "shells", "Shells", 50, 4 ), new( "cells", "Cells", 300, 20 ), new( "rockets", "Rockets", 50, 1 )];

	internal static void Register( MountContext context, IEnumerable<AmmoPool> pools )
	{
		foreach ( var pool in pools )
			context.Add( ResourceType.GameResource, pool.Path, new AmmoLoader( pool.Title, pool.Capacity ) );
	}

	// Map copies can use different resource paths for the same authored ammo settings.
	internal static string PickupVariant( int id, AmmoPool[] pools )
	{
		if ( id == 8 )
		{
			var changes = pools.Where( p => p.Directory != "ammo" ).Select( p => $"{p.Title} +{p.Clip}/{p.Capacity}" );
			var label = string.Join( ", ", changes );
			return label.Length == 0 ? null : $"Backpack ({label})";
		}

		var (slot, clips) = Pickup( id );
		var pool = pools[slot];
		return clips == 0 || pool.Directory == "ammo" ? null : $"{pool.Title} (+{(long)clips * pool.Clip}/{pool.Capacity})";
	}

	internal static (int Slot, int Clips) Pickup( int thing ) => thing switch
	{
		2007 => (0, 1), 2048 => (0, 5),
		2008 => (1, 1), 2049 => (1, 5),
		2047 => (2, 1), 17 => (2, 5),
		2010 => (3, 1), 2046 => (3, 5),
		_ => default
	};
}
