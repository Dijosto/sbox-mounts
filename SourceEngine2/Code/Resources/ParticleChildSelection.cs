using Sandbox;

namespace SourceEngine2;

[Hide]
public sealed class ParticleChildSelection : Component
{
	[Property] public PrefabFile[] Candidates { get; set; } = [];
	[Property] public int Count { get; set; }

	protected override void OnStart()
	{
		int needed = Count;
		for ( int i = 0; i < Candidates.Length && needed > 0; i++ )
		{
			int remaining = Candidates.Length - i;
			if ( needed < remaining && Game.Random.Int( 0, remaining - 1 ) >= needed ) continue;
			GameObject.Clone( Candidates[i], global::Transform.Zero, GameObject );
			needed--;
		}
	}
}
