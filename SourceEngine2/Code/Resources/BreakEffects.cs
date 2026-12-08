using Sandbox;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SourceEngine2;

public abstract partial class Source2GameMount
{
	protected override void PlayBreakEffects( Prop prop, Vector3? hitPosition, Vector3 hitDirection, Vector3 velocity, Vector3 angularVelocity )
	{
		if ( !prop.Model.GetBreakCommands().TryGetValue( "break_create_particle", out var commands ) ) return;

		foreach ( var entry in commands )
		{
			using var document = JsonDocument.Parse( entry );
			var command = document.RootElement;
			string Path( string field ) => command.TryGetProperty( field, out var value ) && value.GetString() is { Length: > 0 } path
				? $"mount://{Ident}/{path}" : null;

			if ( Path( "name" ) is not { } path || PrefabFile.Load( path + ".prefab" ) is not { } prefab ) continue;
			var fragment = Path( "cp0_model" ) is { } modelPath ? Model.Load( modelPath ) : null;
			var points = new List<ParticleControlPoints.Point> { new( 0, fragment, prop.WorldPosition, Path( "cp0_snapshot" ) ) { Orientation = prop.WorldRotation } };
			var body = prop.GetComponent<Rigidbody>();
			var skin = prop.MaterialGroup is { Length: > 0 } group ? prop.Model.GetMaterialGroupIndex( group ) : 0;
			Add( "skin_cp", new Vector3( Math.Max( 0, skin ), 0, 0 ) );
			Add( "damage_position_cp", hitPosition ?? prop.WorldPosition );
			Add( "damage_direction_cp", hitDirection );
			Add( "velocity_cp", velocity );
			Add( "angular_velocity_cp", angularVelocity );
			Add( "local_gravity_cp", prop.Scene.PhysicsWorld.Gravity * (body is { Gravity: false } ? 0 : body?.GravityScale ?? 1) );
			Add( "tint_cp", new Vector3( prop.Tint.r, prop.Tint.g, prop.Tint.b ) );

			var effect = GameObject.Clone( prefab, new CloneConfig { StartEnabled = false, Transform = prop.WorldTransform } );
			effect.Flags |= GameObjectFlags.NotNetworked;
			effect.AddComponent<ParticleControlPoints>().Points = points.ToArray();
			effect.GetOrAddComponent<TemporaryEffect>();
			effect.Enabled = true;

			void Add( string field, Vector3 value )
			{
				if ( command.TryGetProperty( field, out var index ) && index.TryGetInt32( out var cp ) && cp >= 0 )
					points.Add( new( cp, null, value, null ) );
			}
		}
	}
}
