using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal readonly record struct EquipSounds( string Select, string Holster )
{
	public void Apply( Weapon weapon, string mount )
	{
		weapon.SelectSound = Load( Select );
		weapon.HolsterSound = Load( Holster );

		SoundFile Load( string sample ) => string.IsNullOrEmpty( sample ) ? null : SoundFile.Load( $"mount://{mount}/sounds/{sample}.vsnd" );
	}
}
