using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2;

internal sealed class Ammo( string title, int capacity, string propSparks = null, string[] ricochets = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		BaseAmmoResource ammo = propSparks is null ? new BaseAmmoResource() : new BulletAmmo
		{
			PropSparks = GameObject.GetPrefab( $"mount://{Host.Ident}/{propSparks}" ),
			Ricochets = ricochets.Select( path => SoundFile.Load( $"mount://{Host.Ident}/sounds/{path}.vsnd" ) ).ToArray()
		};
		ammo.Title = title;
		ammo.MaxReserve = capacity;
		return ammo;
	}
}
