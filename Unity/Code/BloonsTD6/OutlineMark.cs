using Sandbox;
using System.Collections.Generic;
using System.Linq;
using Unity.Base;

namespace Unity.BloonsTD6;

/// <summary>
/// Which of the stencil's marks an outlined thing (a tower, a beast, a MOAB) draws its models with, so that its outline
/// keeps off only itself. The game's outlines all keep off one shared mark, which is right where its towers never
/// overlap; here they can be put together, and then the one in front lost its outline where the other was behind it.
/// Each takes a mark none near it has.
/// </summary>
sealed class OutlineMark( GameObject owner )
{
	readonly GameObject owner = owner;

	// How near two things are to be given different marks: further apart than this, their outlines never meet.
	const float Near = 600;

	static readonly List<OutlineMark> all = [];

	int mark = -1;
	bool outlined;
	TimeSince looked = 1;
	readonly Dictionary<ModelRenderer, (Model Model, int Mark)> drawn = [];

	/// <summary>
	/// Looks again, a few times a second, at what it draws (an upgrade or a morph changes it) and at what is near it.
	/// </summary>
	public void Update()
	{
		if ( looked < 0.25f || BloonsTD6Mount.Mounted is not { } host ) return;
		looked = 0;
		var renderers = owner.GetComponentsInChildren<ModelRenderer>( true ).ToArray();
		outlined = renderers.Any( r => r.Model is { } model && model.Materials.Any( m => host.SeparatedMaterial( m, 1 ) != m ) );
		lock ( all )
		{
			all.RemoveAll( m => !m.owner.IsValid() );
			if ( !outlined )
			{
				all.Remove( this );
				mark = -1;
				return;
			}
			if ( !all.Contains( this ) ) all.Add( this );
			var near = all.Where( m => m != this && m.mark >= 0 && m.owner.Scene == owner.Scene
				&& m.owner.WorldPosition.DistanceSquared( owner.WorldPosition ) < Near * Near ).ToArray();
			// Of two near with one mark, the one made later takes another.
			bool clashes = mark < 0 || near.Any( m => m.mark == mark && m.owner.Id.CompareTo( owner.Id ) < 0 );
			if ( clashes )
			{
				var taken = near.Select( m => m.mark ).ToHashSet();
				int free = Enumerable.Range( 0, UnityGameMount.Marks ).FirstOrDefault( k => !taken.Contains( k ), -1 );
				if ( free >= 0 || mark < 0 ) mark = System.Math.Max( free, 0 );
			}
		}
		foreach ( var renderer in renderers )
		{
			if ( renderer.Model is not { } model ) continue;
			if ( drawn.TryGetValue( renderer, out var was ) && was.Model == model && was.Mark == mark ) continue;
			drawn[renderer] = (model, mark);
			for ( int i = 0; i < renderer.Materials.Count; i++ )
			{
				var original = renderer.Materials.GetOriginal( i );
				var separated = host.SeparatedMaterial( original, mark );
				renderer.Materials.SetOverride( i, separated == original ? null : separated );
			}
		}
	}
}
