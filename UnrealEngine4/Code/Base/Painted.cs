using Sandbox;
using UnrealEngine4.Base;

namespace UnrealEngine4;

/// <summary>
/// A placed mesh its level's artist painted: the one copy has colours of its own on its vertices, which say
/// where a second layer of its material lies. Its model is made with them as the level starts.
/// </summary>
[Title( "Unreal Painted Mesh" ), Category( "Unreal" ), Icon( "brush" )]
public sealed class Painted : Component
{
	/// <summary>The mount the mesh is from, the mesh, and the component of a level that holds its paint.</summary>
	[Property] public string Mount { get; set; }
	[Property] public string Mesh { get; set; }
	[Property] public string Source { get; set; }

	protected override void OnStart()
	{
		if ( UnrealGameMount.Find( Mount )?.PaintedModel( Mesh, Source ) is not { } model ) return;
		foreach ( var renderer in GetComponents<ModelRenderer>() )
			if ( renderer.RenderType != ModelRenderer.ShadowRenderType.ShadowsOnly ) renderer.Model = model;
	}
}
