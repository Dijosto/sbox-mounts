using Sandbox;
using Sandbox.Mounting;
using System;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class VertexModel( string file, UnrealPackage package, UnrealPackage.Export export ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			using var stream = Host.files.OpenRead( file );
			var source = UnrealVertexMesh.Read( stream, package, export );
			var builder = Model.Builder.WithName( Path );
			var owner = System.IO.Path.GetFileNameWithoutExtension( file );
			const float degrees = 360f / 65536;
			var basis = Rotation.From( -source.Rotation.Pitch * degrees, -source.Rotation.Yaw * degrees, source.Rotation.Roll * degrees );
			float units = Host.UnitsToInches;
			Vector3 Position( int i ) => basis * ToEngine( (source.Positions[i] - source.Origin) * source.Scale ) * units;
			Vector3 Normal( int i )
			{
				uint n = source.Normals[i];
				var normal = new Vector3( (n & 1023) - 512f, ((n >> 10) & 1023) - 512f, ((n >> 20) & 1023) - 512f );
				return basis * ToEngine( normal / source.Scale ).Normal;
			}

			foreach ( var section in source.Faces.GroupBy( face => face.MaterialSlot ) )
			{
				var slot = source.Materials[section.Key].TextureSlot;
				var mesh = new Mesh( Host.LoadMaterial( package, source.Textures[slot], owner ) );
				int[] indices = new int[section.Count() * 3];
				int index = 0;
				foreach ( var face in section )
				{
					indices[index++] = face.A;
					indices[index++] = face.B;
					indices[index++] = face.C;
				}

				var vertices = new Vertex[source.Wedges.Length];
				var bounds = BBox.FromPositionAndSize( Position( source.Wedges[0].Point ), 0 );
				for ( int i = 0; i < vertices.Length; i++ )
				{
					var wedge = source.Wedges[i];
					vertices[i] = new Vertex( Position( wedge.Point ), Normal( wedge.Point ), Vector3.Zero, wedge.Uv );
					bounds = bounds.AddPoint( vertices[i].Position );
				}
				mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				mesh.CreateIndexBuffer( indices.Length, indices );

				// Frame zero is the base mesh. Each subsequent shape is relative to it.
				var deltas = new MorphDelta[vertices.Length];
				for ( int offset = source.VerticesPerFrame; offset < source.Positions.Length; offset += source.VerticesPerFrame )
				{
					for ( int i = 0; i < vertices.Length; i++ )
					{
						int point = offset + source.Wedges[i].Point;
						var position = Position( point );
						deltas[i] = new( i, position - vertices[i].Position, Normal( point ) - vertices[i].Normal );
						bounds = bounds.AddPoint( position );
					}
					mesh.AddMorph( $"frame_{offset / source.VerticesPerFrame}", deltas );
				}
				mesh.Bounds = bounds;
				builder.AddMesh( mesh );
			}
			return builder.Create();
		}
	}
}
