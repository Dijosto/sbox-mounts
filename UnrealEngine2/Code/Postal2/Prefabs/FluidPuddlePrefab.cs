using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FluidPuddlePrefab( string sprite, string ripples, float radius, float maximum ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Fluid Puddle" ) { NetworkMode = NetworkMode.Object };
			var puddle = root.AddComponent<FluidPuddle>();
			puddle.SpritePrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{sprite}" );
			if ( ripples is not null ) puddle.RipplePrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{ripples}" );
				puddle.InitialRadius = radius;
			puddle.MaximumRadius = maximum;
		}
		return builder.Create();
	}
}
