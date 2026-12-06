using Sandbox;

namespace CounterStrike2;

internal sealed class ShatteredGlass : Component
{
	[Property, Sync] public Vector3 ImpactPosition { get; set; }
	[Property, Sync] public float BrokenAt { get; set; }

	protected override void OnPreRender()
	{
		if ( GetComponent<ModelRenderer>() is not { } renderer ) return;
		renderer.Attributes.Set( "DamagePositionObjectSpace", ImpactPosition );
		renderer.Attributes.Set( "$ent_renderbounds", renderer.LocalBounds.Size );
		renderer.Attributes.Set( "$ent_age", Time.Now - BrokenAt );
	}
}
