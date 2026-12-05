using Sandbox.Animation;
using Sandbox.Mounting;

namespace HalfLifeAlyx;

/// <summary>The character's idle and parameter-driven blink, built from her mounted clips.</summary>
sealed class AlyxCharacterGraph : ResourceLoader<AlyxMount>
{
	protected override object Load()
	{
		var model = $"mount://{Host.Ident}/models/characters/alyx/alyx.vmdl";
		var skeleton = Skeleton.Load( $"{model}/skeleton.skel" );
		var idle = Clip.Load( $"{model}/idle_subtle.anim" );
		var blink = Clip.Load( $"{model}/face_blink.anim" );
		if ( skeleton is null || skeleton.IsError || idle is null || idle.IsError || blink is null || blink.IsError )
			return null;

		var graph = Graph.Builder.WithSkeleton( skeleton );
		var eyeBlink = graph.FloatParameter( "flEyeBlink", 0, 1 );
		var layers = graph.Layers( graph.Clip( idle, new() { Looping = true } ) );
		layers.AddLayer( graph.TimeControlledClip( blink, eyeBlink ), new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
		return graph.Create( layers, Path );
	}
}
