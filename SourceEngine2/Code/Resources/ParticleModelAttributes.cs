using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleModelAttributes : ParticleModelRenderer
{
	public enum Field { Color = 6, Alpha = 7 }
	public record struct Binding( string Name, Field Source );

	[Property] public Binding[] Bindings { get; set; } = [];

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
		foreach ( var binding in Bindings )
		{
			if ( binding.Source == Field.Color )
				sceneObject.Attributes.Set( binding.Name, new Vector3( particle.Color.r, particle.Color.g, particle.Color.b ) );
			else
				sceneObject.Attributes.Set( binding.Name, particle.Alpha );
		}
	}
}
