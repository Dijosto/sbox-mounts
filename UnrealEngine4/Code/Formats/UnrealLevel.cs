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
	internal sealed record Placed( string Name, string Class, UnrealExport Export, UnrealProperties Properties, Vector3 Position, Quaternion Rotation, Vector3 Scale )
	{
		/// <summary>
		/// Where each copy of the component's mesh stands, for a component that draws its mesh many times over.
		/// </summary>
		public List<(Vector3 Position, Quaternion Rotation, Vector3 Scale)> Instances { get; init; }

		/// <summary>
		/// Whether the component is left undrawn while the game runs.
		/// </summary>
		public bool Hidden { get; init; }

		/// <summary>
		/// The class of the actor the component belongs to, and what that actor is set to.
		/// </summary>
		public string OwnerClass { get; init; }

		public string OwnerName { get; init; }

		public UnrealProperties Owner { get; init; }

		/// <summary>
		/// The world the component is placed in.
		/// </summary>
		public UnrealLevel Level { get; init; }
	}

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
			// A component not drawn still stands where it is, to be walked on or into; so do all of an actor hidden in the game.
			bool hidden = !values.Bool( "bVisible", true ) || values.Bool( "bHiddenInGame" ) || Properties( export.Outer ).Bool( "bHidden" );
			var placed = new Placed( export.Name, type, new UnrealExport( package, export ), values, place.Position, place.Rotation, place.Scale ) { Hidden = hidden, OwnerClass = package.ClassName( package.Exports[export.Outer - 1] ), OwnerName = package.Exports[export.Outer - 1].Name, Owner = Properties( export.Outer ), Level = this };
			if ( type.Contains( "InstancedStaticMeshComponent" ) ) placed = placed with { Instances = ReadInstances( placed ) };
			Components.Add( placed );
		}
	}

	/// <summary>
	/// The class of the actor a component belongs to.
	/// </summary>
	public string OuterClass( Placed placed ) => placed.Export.Export.Outer > 0 ? package.ClassName( package.Exports[placed.Export.Export.Outer - 1] ) : null;

	Dictionary<int, List<Placed>> actors;

	/// <summary>
	/// Every component of the actor a component belongs to, itself among them.
	/// </summary>
	public List<Placed> Siblings( Placed placed )
	{
		if ( actors is null )
		{
			actors = [];
			foreach ( var component in Components )
			{
				if ( !actors.TryGetValue( component.Export.Export.Outer, out var list ) ) actors[component.Export.Export.Outer] = list = [];
				list.Add( component );
			}
		}
		return actors.GetValueOrDefault( placed.Export.Export.Outer ) ?? [];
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
	/// The colours a level's artist painted on one placed mesh, over the mesh's own: a buffer to each level of
	/// detail that was painted, following the component's properties. None if it was never painted.
	/// </summary>
	internal static Color32[][] ReadPaint( UnrealExport component )
	{
		try
		{
			var reader = component.Open();
			int end = reader.Position + (int)component.Export.Size;
			UnrealProperties.Read( reader );
			if ( reader.ReadBool32() ) reader.Skip( 16 );
			int lods = reader.ReadInt32();
			if ( lods <= 0 || lods > 8 ) return null;
			var paint = new Color32[lods][];
			bool any = false;
			for ( int l = 0; l < lods && reader.Position + 18 <= end; l++ )
			{
				// A level of detail leads with what was stripped from it, and the id of its built lighting.
				reader.Skip( 1 );
				bool stripped = (reader.ReadByte() & 1) != 0;
				reader.Skip( 16 );
				if ( stripped || reader.ReadByte() == 0 ) continue;
				paint[l] = UnrealStaticMesh.ReadColors( reader );
				any |= paint[l] is not null;
			}
			return any ? paint : null;
		}
		catch ( Exception )
		{
			return null;
		}
	}

	/// <summary>
	/// The copies an instanced component draws. They follow its properties as a block of matrices, each
	/// a copy's place within the component.
	/// </summary>
	static List<(Vector3, Quaternion, Vector3)> ReadInstances( Placed placed )
	{
		var instances = new List<(Vector3, Quaternion, Vector3)>();
		try
		{
			var reader = placed.Export.Open();
			UnrealProperties.Read( reader );
			int start = reader.Position;

			// The block is led by the size of a matrix and the count of them; what comes before it differs
			// between kinds of component.
			for ( int at = start + 8; at < start + 64; at++ )
			{
				reader.Position = at;
				if ( reader.ReadInt32() != 64 ) continue;
				int count = reader.ReadInt32();
				if ( count < 0 || count > 1 << 20 ) continue;
				for ( int i = 0; i < count; i++ )
				{
					var m = new System.Numerics.Matrix4x4(
						reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
						reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
						reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
						reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
					var x = new System.Numerics.Vector3( m.M11, m.M12, m.M13 );
					var y = new System.Numerics.Vector3( m.M21, m.M22, m.M23 );
					var z = new System.Numerics.Vector3( m.M31, m.M32, m.M33 );
					var scale = new Vector3( x.Length(), y.Length(), z.Length() );
					if ( scale.x <= 0 || scale.y <= 0 || scale.z <= 0 ) continue;

					// A mirrored copy is a turned one scaled backwards along one axis.
					if ( System.Numerics.Vector3.Dot( System.Numerics.Vector3.Cross( x, y ), z ) < 0 )
					{
						scale.x = -scale.x;
						x = -x;
					}
					x /= MathF.Abs( scale.x ); y /= scale.y; z /= scale.z;
					var turn = Quaternion.CreateFromRotationMatrix( new System.Numerics.Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 ) );
					var local = new Vector3( m.M41, m.M42, m.M43 );
					instances.Add( (placed.Position + (Vector3)System.Numerics.Vector3.Transform( local * placed.Scale, placed.Rotation ), Quaternion.Normalize( placed.Rotation * turn ), placed.Scale * scale) );
				}
				break;
			}
		}
		catch ( Exception )
		{
			// A block cut short leaves the copies read so far.
		}
		return instances;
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
