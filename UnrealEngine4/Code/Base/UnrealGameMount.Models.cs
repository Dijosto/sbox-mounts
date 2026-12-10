using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	// Unreal measures a level of detail by its share of the screen's height, the engine by pixels.
	const float LodReferenceHeight = 1080;

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
		[VertexLayout.Color] public Color32 Color;
	}

	Material DefaultMaterial => Material.Load( "materials/default.vmat" );

	/// <summary>
	/// A mesh bent along a curve, as one component of a level bends it: a length of wall trim or of ivy. The mesh
	/// lies along its X; each slice across that is carried to its place on the curve, turned to the curve's
	/// heading, and rolled, sized and shifted as the curve's ends say.
	/// </summary>
	sealed class SplineMeshLoader( string component ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			var placed = Host.Content.Find( component ).Properties();
			var export = Host.Content.Find( placed.Object( "StaticMesh" ).Path );
			var mesh = new UnrealStaticMesh( export );
			var slots = mesh.Properties.Array( "StaticMaterials" );
			var builder = Model.Builder.WithName( Path );
			if ( mesh.Lods.Length == 0 ) return builder.Create();
			var lod = mesh.Lods[0];

			var curve = placed.Struct( "SplineParams" ) ?? new UnrealProperties();
			Vector3 startPos = curve.Vector( "StartPos" ), startTangent = curve.Vector( "StartTangent", new Vector3( 100, 0, 0 ) );
			Vector3 endPos = curve.Vector( "EndPos", new Vector3( 100, 0, 0 ) ), endTangent = curve.Vector( "EndTangent", new Vector3( 100, 0, 0 ) );
			var startScale = Pair( curve, "StartScale", 1 );
			var endScale = Pair( curve, "EndScale", 1 );
			var startOffset = Pair( curve, "StartOffset", 0 );
			var endOffset = Pair( curve, "EndOffset", 0 );
			float startRoll = curve.Float( "StartRoll" ), endRoll = curve.Float( "EndRoll" );
			var up = placed.Vector( "SplineUpDir", new Vector3( 0, 0, 1 ) );
			bool smooth = placed.Bool( "bSmoothInterpRollScale" );
			int forward = (placed.String( "ForwardAxis" ) ?? "X")[^1] switch { 'Y' => 1, 'Z' => 2, _ => 0 };

			// The mesh's length is what is laid along the curve.
			float least = float.MaxValue, most = float.MinValue;
			foreach ( var position in lod.Positions )
			{
				least = MathF.Min( least, position[forward] );
				most = MathF.Max( most, position[forward] );
			}
			float length = MathF.Max( most - least, 0.0001f );

			var vertices = new List<Vertex>( lod.Positions.Length );
			var bent = new Vector3[lod.Positions.Length];
			var bounds = new BBox();
			for ( int i = 0; i < lod.Positions.Length; i++ )
			{
				var position = lod.Positions[i];
				float along = (position[forward] - least) / length;
				float eased = smooth ? along * along * (3 - 2 * along) : along;

				// The curve between its ends, and the way it heads there.
				float a2 = along * along, a3 = a2 * along;
				var at = startPos * (2 * a3 - 3 * a2 + 1) + startTangent * (a3 - 2 * a2 + along) + endTangent * (a3 - a2) + endPos * (-2 * a3 + 3 * a2);
				var heading = (startPos * (6 * a2 - 6 * along) + startTangent * (3 * a2 - 4 * along + 1) + endTangent * (3 * a2 - 2 * along) + endPos * (-6 * a2 + 6 * along)).Normal;
				var side = Vector3.Cross( up, heading ).Normal;
				var over = Vector3.Cross( heading, side ).Normal;

				var offset = Vector2.Lerp( startOffset, endOffset, eased );
				at += side * offset.x + over * offset.y;
				float roll = MathX.Lerp( startRoll, endRoll, eased );
				var across = side * MathF.Cos( roll ) - over * MathF.Sin( roll );
				var above = over * MathF.Cos( roll ) + side * MathF.Sin( roll );
				var scale = Vector2.Lerp( startScale, endScale, eased );

				// What lay along the mesh's length is the curve; what lay across it stays across.
				var (y, z) = forward switch { 1 => (position.z, position.x), 2 => (position.x, position.y), _ => (position.y, position.z) };
				bent[i] = Host.ToEngine( at + across * (y * scale.x) + above * (z * scale.y) );
				bounds = i == 0 ? new BBox( bent[i], bent[i] ) : bounds.AddPoint( bent[i] );

				Vector3 Turned( Vector3 v )
				{
					var (l, vy, vz) = forward switch { 1 => (v.y, v.z, v.x), 2 => (v.z, v.x, v.y), _ => (v.x, v.y, v.z) };
					return ToEngineDirection( heading * l + across * vy + above * vz ).Normal;
				}
				var tangent = lod.Tangents[i];
				vertices.Add( new Vertex
				{
					Position = bent[i],
					Normal = Turned( lod.Normals[i] ),
					Tangent = new Vector4( Turned( new Vector3( tangent.x, tangent.y, tangent.z ) ), -tangent.w ),
					Uv = lod.TexCoords[0][i],
					Uv2 = lod.TexCoords[Math.Min( 1, lod.TexCoords.Length - 1 )][i],
					Color = lod.Colors is not null && i < lod.Colors.Length ? lod.Colors[i] : Color32.White
				} );
			}

			foreach ( var section in lod.Sections )
			{
				if ( section.Triangles == 0 ) continue;
				var slot = section.Material < slots.Length ? slots[section.Material] as UnrealProperties : null;
				string path = slot?.Object( "MaterialInterface" ).Path;
				var part = new Mesh( Host.LoadMaterial( path ) ?? Host.DefaultMaterial ) { Bounds = bounds };
				part.CreateVertexBuffer( vertices.Count, vertices );
				part.CreateIndexBuffer( section.Triangles * 3, lod.Indices.AsSpan( section.FirstIndex, section.Triangles * 3 ) );
				builder.AddMesh( part );
			}

			// It is as solid as it is drawn.
			var indices = new int[lod.Indices.Length];
			for ( int i = 0; i < indices.Length; i++ ) indices[i] = (int)lod.Indices[i];
			builder.AddCollisionMesh( bent, indices );
			return builder.Create();
		}

		static Vector2 Pair( UnrealProperties curve, string name, float fallback ) =>
			curve.Get( name ) switch { Vector2 pair => pair, Vector3 triple => new Vector2( triple.x, triple.y ), _ => new Vector2( fallback, fallback ) };
	}

	/// <summary>
	/// One piece of a mesh made to break apart. Such a mesh is saved skinned, a bone to each piece; a piece is the
	/// triangles of its bone, a solid thing to be thrown. It is drawn with the materials of the whole mesh it is
	/// the pieces of, as the mesh's own are set only as it breaks.
	/// </summary>
	internal sealed class ChunkLoader( string source, string bone, string whole ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load()
		{
			var mesh = new UnrealSkeletalMesh( Host.Content.Find( source ) );
			var slots = whole is null ? [] : new UnrealStaticMesh( Host.Content.Find( whole ) ).Properties.Array( "StaticMaterials" );
			var builder = Model.Builder.WithName( Path );
			var lod = mesh.Lods[0];
			var corners = new List<Vector3>();
			int drawn = 0;
			foreach ( var section in lod.Sections )
			{
				if ( section.Triangles == 0 || section.Disabled || section.BoneMap.Length == 0 || mesh.Bones[section.BoneMap[0]].Name != bone ) continue;
				var vertices = new List<Vertex>( section.Vertices );
				var bounds = new BBox();
				for ( int i = section.FirstVertex; i < section.FirstVertex + section.Vertices; i++ )
				{
					var position = Host.ToEngine( lod.Positions[i] );
					bounds = vertices.Count == 0 ? new BBox( position, position ) : bounds.AddPoint( position );
					var tangent = lod.Tangents[i];
					vertices.Add( new Vertex
					{
						Position = position,
						Normal = ToEngineDirection( lod.Normals[i] ),
						Tangent = new Vector4( ToEngineDirection( new Vector3( tangent.x, tangent.y, tangent.z ) ), -tangent.w ),
						Uv = lod.TexCoords[0][i],
						Uv2 = lod.TexCoords[Math.Min( 1, lod.TexCoords.Length - 1 )][i],
						Color = Color32.White
					} );
					corners.Add( position );
				}
				var indices = new int[section.Triangles * 3];
				for ( int i = 0; i < indices.Length; i++ ) indices[i] = (int)lod.Indices[section.FirstIndex + i] - section.FirstVertex;

				// The faces a piece has of the whole come first, then those the break gave it.
				var slot = slots.Length == 0 ? null : slots[Math.Min( drawn, slots.Length - 1 )] as UnrealProperties;
				var part = new Mesh( Host.LoadMaterial( slot?.Object( "MaterialInterface" ).Path ) ?? Host.DefaultMaterial ) { Bounds = bounds };
				part.CreateVertexBuffer( vertices.Count, vertices );
				part.CreateIndexBuffer( indices.Length, indices );
				builder.AddMesh( part );
				drawn++;
			}
			if ( corners.Count >= 4 ) builder.AddCollisionHull( corners.ToArray() );
			return builder.Create();
		}
	}

	sealed class StaticMeshLoader( string source ) : ResourceLoader<UnrealGameMount>
	{
		protected override object Load() => Host.BuildStaticMesh( source, Path, null );
	}

	/// <summary>
	/// A static mesh as a model: every level of detail it keeps, and the collision it was set up with. Painted
	/// over, where a level's artist painted the one copy of it, with that copy's colours in place of its own.
	/// </summary>
	internal Model BuildStaticMesh( string source, string name, Color32[][] paint )
	{
		var export = Content.Find( source );
		var mesh = new UnrealStaticMesh( export );
		var slots = mesh.Properties.Array( "StaticMaterials" );
		var builder = Model.Builder.WithName( name );

		for ( int l = 0; l < mesh.Lods.Length; l++ )
		{
			var lod = mesh.Lods[l];
			var colors = paint is not null && l < paint.Length && paint[l] is { } own && own.Length == lod.Positions.Length ? own : lod.Colors;
			var vertices = new List<Vertex>( lod.Positions.Length );
			var bounds = new BBox();
			for ( int i = 0; i < lod.Positions.Length; i++ )
			{
				var position = ToEngine( lod.Positions[i] );
				bounds = i == 0 ? new BBox( position, position ) : bounds.AddPoint( position );
				var tangent = lod.Tangents[i];
				vertices.Add( new Vertex
				{
					Position = position,
					Normal = ToEngineDirection( lod.Normals[i] ),
					// Mirroring the space flips which way the bitangent runs.
					Tangent = new Vector4( ToEngineDirection( new Vector3( tangent.x, tangent.y, tangent.z ) ), -tangent.w ),
					Uv = lod.TexCoords[0][i],
					Uv2 = lod.TexCoords[Math.Min( 1, lod.TexCoords.Length - 1 )][i],
					// Unreal paints its vertices with masks for a material's graph to read: a material of two layers
					// reads where its second lies. One never painted is white all through.
					Color = colors is not null && i < colors.Length ? colors[i] : Color32.White
				} );
			}

			foreach ( var section in lod.Sections )
			{
				if ( section.Triangles == 0 ) continue;
				var slot = section.Material < slots.Length ? slots[section.Material] as UnrealProperties : null;
				var material = LoadMaterial( slot?.Object( "MaterialInterface" ).Path ) ?? DefaultMaterial;
				var part = new Mesh( material ) { Bounds = bounds };
				part.CreateVertexBuffer( vertices.Count, vertices );
				part.CreateIndexBuffer( section.Triangles * 3, lod.Indices.AsSpan( section.FirstIndex, section.Triangles * 3 ) );
				builder.AddMesh( part, l );
			}

			// Unreal draws a level of detail while the bounds' diameter covers no more of the screen than its size.
			if ( l > 0 && l < 8 && mesh.ScreenSizes[l] > 0 )
				builder.WithLodDistance( l, 100 * mesh.Radius * Scale / (LodReferenceHeight * mesh.ScreenSizes[l]) );
		}

		// A painted copy is only drawn: what stands in its place is the mesh itself.
		if ( paint is null ) AddCollision( builder, mesh, export.Content.Resolve( mesh.BodySetup ) );
		return builder.Create();
	}

	/// <summary>
	/// The model of one placed mesh as its level's artist painted it, made when it is first asked for.
	/// </summary>
	internal Model PaintedModel( string mesh, string component )
	{
		lock ( paintedModels )
		{
			if ( paintedModels.TryGetValue( component, out var known ) ) return known;
		}
		Model model = null;
		try
		{
			if ( Content.Find( component ) is { } placed && UnrealLevel.ReadPaint( placed ) is { } paint ) model = BuildStaticMesh( mesh, $"{ResourcePath( component )}.painted", paint );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Ident}: painted {component}: {e.Message}" );
		}
		lock ( paintedModels ) paintedModels[component] = model;
		return model;
	}

	readonly Dictionary<string, Model> paintedModels = new( StringComparer.OrdinalIgnoreCase );

	// The mounts there are, by name: what stands in a level asks its own for what only it can make.
	static readonly Dictionary<string, UnrealGameMount> mounted = new( StringComparer.OrdinalIgnoreCase );

	internal static UnrealGameMount Find( string ident )
	{
		lock ( mounted ) return ident is not null && mounted.TryGetValue( ident, out var mount ) ? mount : null;
	}

	/// <summary>
	/// Gives a model the collision Unreal set its mesh up with: the simple shapes of its body, or
	/// the mesh's own triangles where it is told to collide as drawn.
	/// </summary>
	void AddCollision( ModelBuilder builder, UnrealStaticMesh mesh, UnrealExport body )
	{
		var setup = body?.Properties();
		if ( setup is null || mesh.Lods.Length == 0 ) return;
		if ( setup.Struct( "DefaultInstance" )?.String( "CollisionProfileName" ) == "NoCollision" ) return;
		if ( setup.String( "CollisionTraceFlag", "" ).EndsWith( "UseComplexAsSimple" ) )
		{
			var lod = mesh.Lods[0];
			var indices = new List<int>();
			foreach ( var section in lod.Sections )
				if ( section.Collides ) indices.AddRange( lod.Indices.AsSpan( section.FirstIndex, section.Triangles * 3 ) );
			if ( indices.Count == 0 ) return;
			var positions = Array.ConvertAll( lod.Positions, ToEngine );
			builder.AddCollisionMesh( positions, indices.ToArray() );
			return;
		}

		var shapes = setup.Struct( "AggGeom" );
		if ( shapes is null ) return;
		foreach ( UnrealProperties hull in shapes.Array( "ConvexElems" ) )
		{
			var points = hull.Array( "VertexData" );
			if ( points.Length < 4 ) continue;
			var corners = new Vector3[points.Length];
			for ( int i = 0; i < points.Length; i++ ) corners[i] = ToEngine( (Vector3)points[i] );
			builder.AddCollisionHull( corners );
		}
		foreach ( UnrealProperties box in shapes.Array( "BoxElems" ) )
		{
			var size = new Vector3( box.Float( "X" ), box.Float( "Y" ), box.Float( "Z" ) ) * 0.5f * Scale;
			builder.AddCollisionBox( size, ToEngine( box.Vector( "Center" ) ), ToEngine( box.Get<UnrealRotator>( "Rotation" ) ) );
		}
		foreach ( UnrealProperties sphere in shapes.Array( "SphereElems" ) )
			builder.AddCollisionSphere( sphere.Float( "Radius" ) * Scale, ToEngine( sphere.Vector( "Center" ) ) );
		foreach ( UnrealProperties capsule in shapes.Array( "SphylElems" ) )
		{
			// A capsule runs along its own Z, its length the cylinder between the caps.
			var rotation = ToEngine( capsule.Get<UnrealRotator>( "Rotation" ) );
			var centre = ToEngine( capsule.Vector( "Center" ) );
			var half = rotation.Up * capsule.Float( "Length" ) * 0.5f * Scale;
			builder.AddCollisionCapsule( centre + half, centre - half, capsule.Float( "Radius" ) * Scale );
		}
	}

	/// <summary>
	/// An Unreal rotation in the engine's space.
	/// </summary>
	internal static Rotation ToEngine( UnrealRotator rotator )
	{
		// Unreal turns yaw about Z, then pitch about Y, then roll about X, in its left-handed space.
		float pitch = rotator.Pitch * MathF.PI / 360f, yaw = rotator.Yaw * MathF.PI / 360f, roll = rotator.Roll * MathF.PI / 360f;
		float sp = MathF.Sin( pitch ), cp = MathF.Cos( pitch ), sy = MathF.Sin( yaw ), cy = MathF.Cos( yaw ), sr = MathF.Sin( roll ), cr = MathF.Cos( roll );
		return ToEngine( new Vector4( cr * sp * sy - sr * cp * cy, -cr * sp * cy - sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy ) );
	}

	/// <summary>
	/// An Unreal quaternion in the engine's space: mirrored on Y as positions are.
	/// </summary>
	internal static Rotation ToEngine( Vector4 quaternion ) => new( -quaternion.x, quaternion.y, -quaternion.z, quaternion.w );
}
