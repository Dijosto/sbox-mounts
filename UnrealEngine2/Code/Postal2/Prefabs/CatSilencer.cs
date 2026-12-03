using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record CatSilencer( string ModelPath, string GraphPath, string Skin )
{
	public SkinnedModelRenderer Create( GameObject parent, Transform placement, string mount, bool firstPerson )
	{
		var child = new GameObject( parent, firstPerson, "Cat silencer" ) { LocalTransform = placement };
		var renderer = child.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( $"mount://{mount}/{ModelPath}" );
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = Graph.Load( $"mount://{mount}/{GraphPath}" );
		renderer.Materials.SetOverride( 0, Material.Load( $"mount://{mount}/materials/{Skin}.vmat" ) );
		renderer.RenderOptions.Game = !firstPerson;
		renderer.RenderOptions.Overlay = firstPerson;
		return renderer;
	}
}
