using System;
using System.Collections.Generic;
using Quaternion = System.Numerics.Quaternion;

namespace UnrealEngine4.Formats;

/// <summary>
/// What a world's package places: its components where they stand, and the worlds it streams in beside itself.
/// Places are in Unreal's centimetres, with its axes.
/// </summary>
internal sealed class UnrealLevel
{
	/// <summary>
	/// A component placed in the world.
	/// </summary>
	internal sealed record Placed( string Name, string Class, UnrealExport Export, UnrealProperties Properties, Vector3 Position, Quaternion Rotation, Vector3 Scale );

	public List<Placed> Components { get; } = [];

	/// <summary>
	/// The packages of the worlds streamed in with this one.
	/// </summary>
	public List<string> SubLevels { get; } = [];

	readonly UnrealPackage package;
	readonly Dictionary<int, UnrealProperties> properties = [];
	readonly Dictionary<int, (Vector3 Position, Quaternion Rotation, Vector3 Scale)?> places = [];

	public UnrealLevel( UnrealPackage package )
	{
		this.package = package;
		for ( int i = 0; i < package.Exports.Length; i++ )
		{
			var export = package.Exports[i];
			string type = package.ClassName( export ) ?? "";
			if ( type.StartsWith( "LevelStreaming" ) )
			{
				var streaming = new UnrealExport( package, export ).Properties();
				string world = streaming.String( "WorldAsset" ) ?? streaming.Object( "WorldAsset" ).Path;
				if ( world is not null ) SubLevels.Add( world.Split( '.' )[0] );
				continue;
			}
			if ( !type.EndsWith( "Component" ) && !type.EndsWith( "Component_C" ) ) continue;

			// A component of a class's own defaults is no part of the world.
			if ( export.Outer <= 0 || export.Name.EndsWith( "_GEN_VARIABLE" ) || package.Exports[export.Outer - 1].Name.StartsWith( "Default__" ) ) continue;
			if ( Place( i + 1, 0 ) is not { } place ) continue;
			var values = Properties( i + 1 );
			if ( !values.Bool( "bVisible", true ) || values.Bool( "bHiddenInGame" ) ) continue;

			// An actor hidden in the game hides all its components.
			var actor = Properties( export.Outer );
			if ( actor.Bool( "bHidden" ) ) continue;
			Components.Add( new Placed( export.Name, type, new UnrealExport( package, export ), values, place.Position, place.Rotation, place.Scale ) );
		}
	}

	UnrealProperties Properties( int index )
	{
		if ( properties.TryGetValue( index, out var read ) ) return read;
		try
		{
			read = package.Content.Inherited( new UnrealExport( package, package.Exports[index - 1] ) );
		}
		catch ( Exception )
		{
			read = new UnrealProperties();
		}
		return properties[index] = read;
	}

	/// <summary>
	/// Where a component stands in the world: its own place within the component it is attached to, and so on up.
	/// </summary>
	(Vector3 Position, Quaternion Rotation, Vector3 Scale)? Place( int index, int depth )
	{
		if ( index <= 0 || depth > 32 ) return null;
		if ( places.TryGetValue( index, out var known ) ) return known;
		var values = Properties( index );
		var position = values.Vector( "RelativeLocation" );
		var rotation = ToQuaternion( values.Get<UnrealRotator>( "RelativeRotation" ) );
		var scale = values.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) );

		var parent = values.Object( "AttachParent" );
		if ( !parent.IsNull && parent.Index > 0 && Place( parent.Index, depth + 1 ) is { } above )
		{
			if ( !values.Bool( "bAbsoluteLocation" ) ) position = above.Position + (Vector3)System.Numerics.Vector3.Transform( position * above.Scale, above.Rotation );
			if ( !values.Bool( "bAbsoluteRotation" ) ) rotation = Quaternion.Normalize( above.Rotation * rotation );
			if ( !values.Bool( "bAbsoluteScale" ) ) scale *= above.Scale;
		}
		places[index] = (position, rotation, scale);
		return (position, rotation, scale);
	}

	/// <summary>
	/// The quaternion of Unreal's pitch, yaw and roll, in degrees: yaw about Z, then pitch about Y, then roll about X.
	/// </summary>
	internal static Quaternion ToQuaternion( UnrealRotator rotator )
	{
		float pitch = rotator.Pitch * MathF.PI / 360f, yaw = rotator.Yaw * MathF.PI / 360f, roll = rotator.Roll * MathF.PI / 360f;
		float sp = MathF.Sin( pitch ), cp = MathF.Cos( pitch ), sy = MathF.Sin( yaw ), cy = MathF.Cos( yaw ), sr = MathF.Sin( roll ), cr = MathF.Cos( roll );
		return new Quaternion( cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy );
	}
}
