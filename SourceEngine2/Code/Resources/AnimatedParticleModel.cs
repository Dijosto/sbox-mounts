using Sandbox;
using Sandbox.Animation;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class AnimatedParticleModel : ParticleModelAttributes
{
	[Property] public float FramesPerSecond { get; set; } = 30;

	[Property] public ParticleFloat? ManualFrame { get; set; }
	[Property] public bool LoopFrames { get; set; }

	Model staticModel;
	readonly Dictionary<Model, (Graph Graph, float FrameRate, int Frames)> sequences = new();
	readonly Dictionary<Particle, (SceneModel Model, float Speed, int Frames)> active = new();

	protected override void OnParticleCreated( Particle particle )
	{
		if ( Choices.Count == 1 && staticModel is not null && Choices[0].Model == staticModel )
		{
			base.OnParticleCreated( particle );
			return;
		}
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
				if ( clip is { FrameRate: > 0, FrameCount: > 0 } )
				{
					Graph graph;
					if ( ManualFrame.HasValue )
					{
						var skeleton = Skeleton.Load( $"{model.ResourcePath}/skeleton.skel" );
						if ( skeleton is null || skeleton.IsError ) { sceneModel.Delete(); return; }
						var builder = Graph.Builder.WithSkeleton( skeleton );
						graph = builder.Create( builder.Pose( clip, builder.FloatParameter( "frame", 0, 1 ) ) );
					}
					else graph = Graph.FromVmdlSequence( model.ResourcePath, name );
					sequence = (graph, clip.FrameRate, clip.FrameCount);
				}
			}
			if ( names.Count == 0 && Choices.Count == 1 )
			{
				staticModel = model;
				sceneModel.Delete();
				base.OnParticleCreated( particle );
				return;
			}
			if ( names.Count == 0 ) sequence.Frames = -1;
			sequences.Add( model, sequence );
		}
		if ( sequence.Graph is null && sequence.Frames >= 0 )
		{
			sceneModel.Delete();
			return;
		}

		sceneModel.UseAnimGraph = sequence.Graph is not null;
		sceneModel.Animation.Graph = sequence.Graph;
		sceneModel.MeshGroupMask = entry.BodyGroups;
		sceneModel.SetMaterialGroup( entry.MaterialGroup );
		sceneModel.SetMaterialOverride( MaterialOverride );
		sceneModel.Flags.CastShadows = CastShadows;
		sceneModel.Tags.SetFrom( GameObject.Tags );
		RenderOptions.Apply( sceneModel );
		active.Add( particle, (sceneModel, sequence.FrameRate > 0 ? FramesPerSecond / sequence.FrameRate : 0, sequence.Frames) );
	}

	protected override void OnAfterStep( float delta )
	{
		foreach ( var (particle, state) in active )
		{
			var model = state.Model;
			model.Transform = new Transform( particle.Position, particle.Angles.ToRotation(), particle.Size * Scale.Evaluate( particle, 2356 ) );
			model.ColorTint = particle.Color.WithAlphaMultiplied( particle.Alpha );
			OnModelUpdated( particle, model );
			if ( state.Frames < 0 ) continue;
			if ( ManualFrame is { } frame )
			{
				float index = frame.Evaluate( particle, 1561 );
				if ( LoopFrames ) index -= MathF.Floor( index / state.Frames ) * state.Frames;
				model.Animation.Parameters.Set( "frame", state.Frames > 1 ? Math.Clamp( index / (state.Frames - 1), 0, 1 ) : 0f );
			}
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
		if ( ManualFrame.HasValue ) foreach ( var sequence in sequences.Values ) sequence.Graph?.Dispose();
		sequences.Clear();
		staticModel = null;
	}
}
