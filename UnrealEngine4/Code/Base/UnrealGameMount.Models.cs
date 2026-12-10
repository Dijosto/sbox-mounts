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
		protected override object Load()
		{
			var export = Host.Content.Find( source );
			var mesh = new UnrealStaticMesh( export );
			var slots = mesh.Properties.Array( "StaticMaterials" );
			var builder = Model.Builder.WithName( Path );

			for ( int l = 0; l < mesh.Lods.Length; l++ )
			{
				var lod = mesh.Lods[l];
				var vertices = new List<Vertex>( lod.Positions.Length );
				var bounds = new BBox();
				for ( int i = 0; i < lod.Positions.Length; i++ )
				{
					var position = Host.ToEngine( lod.Positions[i] );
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
						// Unreal paints its vertices with masks for a material's graph to read; here a vertex's colour tints it.
						Color = Color32.White
					} );
				}

				foreach ( var section in lod.Sections )
				{
					if ( section.Triangles == 0 ) continue;
					var slot = section.Material < slots.Length ? slots[section.Material] as UnrealProperties : null;
					var material = Host.LoadMaterial( slot?.Object( "MaterialInterface" ).Path ) ?? Host.DefaultMaterial;
					var part = new Mesh( material ) { Bounds = bounds };
					part.CreateVertexBuffer( vertices.Count, vertices );
					part.CreateIndexBuffer( section.Triangles * 3, lod.Indices.AsSpan( section.FirstIndex, section.Triangles * 3 ) );
					builder.AddMesh( part, l );
				}

				// Unreal draws a level of detail while the bounds' diameter covers no more of the screen than its size.
				if ( l > 0 && l < 8 && mesh.ScreenSizes[l] > 0 )
					builder.WithLodDistance( l, 100 * mesh.Radius * Host.Scale / (LodReferenceHeight * mesh.ScreenSizes[l]) );
			}

			Host.AddCollision( builder, mesh, export.Content.Resolve( mesh.BodySetup ) );
			return builder.Create();
		}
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
