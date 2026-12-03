using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class WeaponSound( string samplePath, float volume = 1, RangedFloat? pitch = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var sample = SoundFile.Load( $"mount://{Host.Ident}/{samplePath}" );
		return sample is null ? null : new SoundEvent { Sounds = [sample], Pitch = pitch ?? Host.FirearmPitch, Volume = volume };
	}
}
