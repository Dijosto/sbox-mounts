using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleModelAttributes : ParticleModelRenderer
{
	public enum Field { Color = 6, Alpha = 7 }
	public record struct Binding( string Name, Field Source );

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
			&& ReadAxis( input.GetValueOrDefault( "m_FloatComponentX" ), out scale.X )
			&& ReadAxis( input.GetValueOrDefault( "m_FloatComponentY" ), out scale.Y )
			&& ReadAxis( input.GetValueOrDefault( "m_FloatComponentZ" ), out scale.Z );
	}

	static bool ReadAxis( object value, out ParticleFloat axis )
	{
		axis = 0;
		if ( ParticleLiteral.Scalar( value, out float constant ) )
		{
			axis = constant;
			return true;
		}
		if ( value is not Dictionary<string, object> input || input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_FLOAT"
			|| Number( "m_nScalarAttribute", 3 ) != 26 || input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED")
			|| input.GetValueOrDefault( "m_nMapType" ) is not ("PF_MAP_TYPE_REMAP" or "PF_MAP_TYPE_REMAP_BIASED") ) return false;
		float low = Number( "m_flInput0", 0 ), high = Number( "m_flInput1", 1 );
		if ( !(low < high) ) return false;
		float start = Number( "m_flOutput0", 0 ), end = Number( "m_flOutput1", 1 );
		float bias = 0.5f;
		if ( input.GetValueOrDefault( "m_nMapType" ) is "PF_MAP_TYPE_REMAP_BIASED" )
		{
			if ( input.GetValueOrDefault( "m_nBiasType" ) is not (null or "PF_BIAS_TYPE_STANDARD") ) return false;
			bias = (Number( "m_flBiasParameter", 0 ) + 1) * 0.5f;
		}
		if ( bias <= 0 || bias >= 1 || start == end ) axis = bias >= 1 ? end : start;
		else
		{
			var curve = bias == 0.5f ? new Curve( new Curve.Frame( 0, start ) { Mode = Curve.HandleMode.Linear },
				new Curve.Frame( 1, end ) { Mode = Curve.HandleMode.Linear } ) : ParticleRadius.BiasedCurve( start, end, bias );
			curve.TimeRange = new( low, high );
			axis = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, CurveA = curve };
		}
		return true;

		float Number( string key, float fallback ) => Convert.ToSingle( input.GetValueOrDefault( key ) ?? fallback );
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
