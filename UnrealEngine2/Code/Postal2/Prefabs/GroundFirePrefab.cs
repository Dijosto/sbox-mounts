using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GroundFirePrefab( string ring, string puddle, float radius, float growth, float checkTime, float lifetime, float fade, float wait, string sound, float damage ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Ground fire" ) { NetworkMode = NetworkMode.Object };
			var fire = root.AddComponent<GroundFire>();
			fire.Ring = GameObject.GetPrefab( $"mount://{Host.Ident}/{ring}" );
			fire.Puddle = GameObject.GetPrefab( $"mount://{Host.Ident}/{puddle}" );
			fire.SpreadRadius = radius;
			fire.GrowthTime = growth;
			fire.CheckTime = checkTime;
			fire.Lifetime = lifetime;
			fire.FadeTime = fade;
			fire.WaitAfterFade = wait;
			fire.BurningSound = root.AddComponent<SoundPointComponent>();
			fire.BurningSound.Enabled = false;
			fire.BurningSound.SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{sound}" );
			fire.DamagePerSecond = damage;
		}
		return builder.Create();
	}
}
