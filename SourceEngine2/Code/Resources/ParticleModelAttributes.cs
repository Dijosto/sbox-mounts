using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public class ParticleModelAttributes : ParticleModelRenderer
{
	public enum Field { Color = 6, Alpha = 7 }
	public record struct Binding( string Name, Field Source );

	[Property] public bool OrientForward { get; set; }
	[Property] public bool OrientZ { get; set; }
	[Property] public Vector3 DefaultNormal { get; set; } = Vector3.Up;
	[Property] public bool IgnoreRadius { get; set; }
	[Property] public bool SnapshotSubModel { get; set; }
	[Property] public Color ColorScale { get; set; } = Color.White;
	[Property] public Binding[] Bindings { get; set; } = [];
	[Property] public ParticleVector3? ComponentScale { get; set; }

	[Property] public int ModelControlPoint { get; set; } = -1;
	[Property] public int SkinControlPoint { get; set; } = -1;
	[Property] public string[] FallbackModelPaths { get; set; } = [];
	List<ModelEntry> authoredChoices;

	protected override void OnEnabled()
	{
		if ( ModelControlPoint >= 0 || SkinControlPoint >= 0 )
		{
			var inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
			var model = inputs?.Find( ModelControlPoint )?.Model;
			var skin = inputs?.Find( SkinControlPoint )?.Value;
			authoredChoices = Choices;
			if ( model is { IsError: false } ) Choices = [model];
			else if ( ModelControlPoint >= 0 )
			{
				Choices = new( FallbackModelPaths.Length );
				foreach ( var path in FallbackModelPaths )
					if ( Model.Load( path ) is { IsError: false } fallback ) Choices.Add( fallback );
			}
			else if ( skin.HasValue )
				Choices = authoredChoices.ConvertAll( e => new ModelEntry { Model = e.Model, BodyGroups = e.BodyGroups, MaterialGroup = e.MaterialGroup } );

			if ( skin is { } value )
			{
				int index = (int)value.x;
				foreach ( var choice in Choices )
					if ( choice.Model is { } source && (uint)index < source.MaterialGroupCount )
						choice.MaterialGroup = source.GetMaterialGroupName( index );
			}
			if ( Choices.Count == 0 ) return;
		}
		base.OnEnabled();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		if ( authoredChoices is null ) return;
		Choices = authoredChoices;
		authoredChoices = null;
	}

	internal static bool ReadScale( object value, out ParticleVector3 scale )
	{
		scale = default;
		if ( ParticleLiteral.Vector( value, out var literal ) )
		{
			scale = literal;
			return true;
		}
		return value is Dictionary<string, object> input && input.GetValueOrDefault( "m_nType" ) is "PVEC_TYPE_FLOAT_COMPONENTS"
			&& ParticleLiteral.RemappedScalar( input.GetValueOrDefault( "m_FloatComponentX" ), 26, out scale.X )
			&& ParticleLiteral.RemappedScalar( input.GetValueOrDefault( "m_FloatComponentY" ), 26, out scale.Y )
			&& ParticleLiteral.RemappedScalar( input.GetValueOrDefault( "m_FloatComponentZ" ), 26, out scale.Z );
	}


	internal static Binding[] Read( object[] variables )
	{
		var bindings = new Binding[variables.Length];
		for ( int i = 0; i < variables.Length; i++ )
		{
			if ( variables[i] is not Dictionary<string, object> { Count: 2 } entry
				|| entry.GetValueOrDefault( "m_strVariable" ) is not string { Length: > 0 } name
				|| !int.TryParse( entry.GetValueOrDefault( "m_nVariableField" )?.ToString(), out int field )
				|| (Field)field is not (Field.Color or Field.Alpha) ) return null;

			bindings[i] = new( name, (Field)field );
		}
		return bindings;
	}

	protected override void OnModelUpdated( Particle particle, SceneObject sceneObject )
	{
		if ( OrientZ || OrientForward )
		{
			var normal = particle.Get<Vector3>( "SourceEngine2.Normal" );
			normal = (normal.IsNearlyZero() ? DefaultNormal : normal).Normal;
			if ( !normal.IsNearlyZero() )
			{
				var right = new Vector3( float.Lerp( normal.z, 1, normal.y * normal.y ), 0, -normal.x );
				var up = normal.Cross( right );
				var basis = OrientZ ? Rotation.LookAt( up, normal ) : Rotation.LookAt( normal, up );
				var transform = sceneObject.Transform;
				sceneObject.Transform = transform.WithRotation( basis * transform.Rotation );
			}
		}
		if ( SnapshotSubModel && sceneObject.Model.Parts.Count == 1 )
		{
			var choices = sceneObject.Model.Parts.All[0].Choices;
			int index = (int)particle.Get<float>( ParticleSnapshotInitializer.ScratchFloatKey );
			if ( (uint)index < choices.Count && sceneObject.MeshGroupMask != choices[index].Mask )
				sceneObject.MeshGroupMask = choices[index].Mask;
		}
		if ( ColorScale != Color.White )
			sceneObject.ColorTint = (particle.Color * ColorScale).WithAlphaMultiplied( particle.Alpha );
		if ( IgnoreRadius || ComponentScale.HasValue )
		{
			var transform = sceneObject.Transform;
			var size = IgnoreRadius ? Vector3.One : transform.Scale;
			if ( ComponentScale is { } scale )
			{
				float field = scale.IsConstant ? 0 : ParticleSpeedField.Value( particle );
				size *= scale.Evaluate( field, 0, 0, 0 );
			}
			sceneObject.Transform = transform.WithScale( size );
		}
		foreach ( var binding in Bindings )
		{
			if ( binding.Source == Field.Color )
				sceneObject.Attributes.Set( binding.Name, new Vector3( particle.Color.r, particle.Color.g, particle.Color.b ) );
			else
				sceneObject.Attributes.Set( binding.Name, particle.Alpha );
		}
	}
}
