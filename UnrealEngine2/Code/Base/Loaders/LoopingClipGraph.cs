using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class LoopingClipGraph( string model, string sequence ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var clip = Clip.Load( $"mount://{Host.Ident}/{model}/{sequence}.anim" );
		var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
		return graph.Create( graph.Clip( clip, new() { Looping = true, SampleRootMotion = false } ), Path );
	}
}
