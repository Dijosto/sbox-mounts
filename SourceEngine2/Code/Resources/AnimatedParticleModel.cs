using Sandbox;
using Sandbox.Animation;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class AnimatedParticleModel : ParticleModelAttributes
{
	[Property] public float FramesPerSecond { get; set; } = 30;

	readonly Dictionary<Model, (Graph Graph, float FrameRate)> sequences = new();
	readonly Dictionary<Particle, (SceneModel Model, float Speed)> active = new();

	protected override void OnParticleCreated( Particle particle )
	{
		var entry = Game.Random.FromList( Choices );
		if ( entry?.Model is not { } model ) return;

		var sceneModel = new SceneModel( Scene.SceneWorld, model, global::Transform.Zero );
		if ( !sequences.TryGetValue( model, out var sequence ) )
		{
			var names = sceneModel.CurrentSequence.SequenceNames;
			if ( names.Count > 0 )
			{
				var name = names[0];
				var clip = Clip.Load( $"{model.ResourcePath}/{name}.anim" );
				if ( clip is { FrameRate: > 0 } )
					sequence = (Graph.FromVmdlSequence( model.ResourcePath, name ), clip.FrameRate);
			}
			sequences.Add( model, sequence );
		}
		if ( sequence.Graph is null )
		{
			sceneModel.Delete();
			return;
		}

		sceneModel.UseAnimGraph = true;
		sceneModel.Animation.Graph = sequence.Graph;
		sceneModel.MeshGroupMask = entry.BodyGroups;
		sceneModel.SetMaterialGroup( entry.MaterialGroup );
		sceneModel.SetMaterialOverride( MaterialOverride );
		sceneModel.Flags.CastShadows = CastShadows;
		sceneModel.Tags.SetFrom( GameObject.Tags );
		RenderOptions.Apply( sceneModel );
		active.Add( particle, (sceneModel, FramesPerSecond / sequence.FrameRate) );
	}

	protected override void OnAfterStep( float delta )
	{
		foreach ( var (particle, state) in active )
		{
			var model = state.Model;
			model.Transform = new Transform( particle.Position, particle.Angles.ToRotation(), particle.Size * Scale.Evaluate( particle, 2356 ) );
			model.ColorTint = particle.Color.WithAlphaMultiplied( particle.Alpha );
			OnModelUpdated( particle, model );
			model.Update( delta * state.Speed );
		}
	}

	protected override void OnParticleDestroyed( Particle particle )
	{
		if ( active.Remove( particle, out var state ) ) state.Model.Delete();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		foreach ( var state in active.Values ) state.Model.Delete();
		active.Clear();
		sequences.Clear();
	}
}
