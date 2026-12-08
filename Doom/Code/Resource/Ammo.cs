namespace Doom;

internal sealed class AmmoLoader( string title, int capacity ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = capacity };
}

internal static class AmmoPools
{
	internal static readonly (string Name, int Capacity, int Clip)[] Pools =
		[ ("bullets", 200, 10), ("shells", 50, 4), ("rockets", 50, 1), ("cells", 300, 20) ];

	internal static void Register( MountContext context )
	{
		foreach ( var (name, capacity, _) in Pools )
			context.Add( ResourceType.GameResource, $"ammo/{name}.ammo", new AmmoLoader( char.ToUpperInvariant( name[0] ) + name[1..], capacity ) );
	}

	internal static (string Pool, int Amount) Pickup( int thing ) => thing switch
	{
		2007 => ("bullets", 10),
		2048 => ("bullets", 50),
		2008 => ("shells", 4),
		2049 => ("shells", 20),
		2010 => ("rockets", 1),
		2046 => ("rockets", 5),
		2047 => ("cells", 20),
		17 => ("cells", 100),
		_ => default
	};
}
