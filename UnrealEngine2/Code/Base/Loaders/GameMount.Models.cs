using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	protected abstract float UnitsToInches { get; }
	static Vector3 ToEngine( Vector3 v ) => new( v.x, -v.y, v.z );

	sealed class StaticModel( string file, UnrealPackage package, UnrealPackage.Export export, UnrealPackage.Export physics ) : ResourceLoader<GameMount>
	{
		protected override object Load() => Build( Model.Builder.WithName( Path ) ).Create();

		public ModelBuilder Build( ModelBuilder builder, int bone = -1, Transform bind = default, string[] skins = null )
		{
			using var stream = Host.files.OpenRead( file );
			var source = UnrealStaticMesh.Read( stream, package, export );
			var vertices = new Vertex[source.Vertices.Length];
			Vector2[] primary = null, secondary = null;
			foreach ( var channel in source.Uvs )
			{
				if ( channel.Channel == 0 ) primary = channel.Coordinates;
				if ( channel.Channel == 1 ) secondary = channel.Coordinates;
			}
			float scale = Host.UnitsToInches;
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var src = source.Vertices[i];
				ref var vertex = ref vertices[i];
				vertex = new Vertex( ToEngine( src.Position ) * scale ) { Normal = ToEngine( src.Normal ) };
				if ( primary is not null ) vertex.TexCoord0 = new( primary[i].x, primary[i].y, 0, 0 );
				if ( secondary is not null ) vertex.TexCoord1 = new( secondary[i].x, secondary[i].y, 0, 0 );
				if ( source.Colors.Length == vertices.Length )
				{
					uint color = source.Colors[i];
					vertex.Color = new Color32( (byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24) );
				}
			}

			string owner = System.IO.Path.GetFileNameWithoutExtension( file );
			for ( int i = 0; i < source.Sections.Length; i++ )
			{
				var section = source.Sections[i];
				if ( section.PrimitiveCount == 0 ) continue;
				if ( section.IsStrip != 0 ) throw new InvalidDataException( "Triangle strip static mesh section." );
				var indices = new int[section.PrimitiveCount * 3];
				for ( int j = 0; j < indices.Length; j++ ) indices[j] = source.Indices[section.FirstIndex + j] - section.MinVertex;
				var material = Host.LoadMaterial( package, source.Materials[i], owner );
				var range = vertices.AsSpan( section.MinVertex, section.MaxVertex - section.MinVertex + 1 );
				if ( source.UseVertexColor && material is { IsError: false } )
				{
					foreach ( var vertex in range )
					{
						if ( vertex.Color.r == 255 && vertex.Color.g == 255 && vertex.Color.b == 255 ) continue;
						material = WithVertexLighting( material );
						break;
					}
				}
				if ( skins is not null && i < skins.Length && skins[i] is { } skin )
					material = Material.Load( $"mount://{Host.Ident}/{skin}" );
				var mesh = new Mesh( material );
				if ( bone < 0 ) mesh.CreateVertexBuffer<Vertex>( range.Length, range );
				else
				{
					var rigid = new RigidVertex[range.Length];
					for ( int j = 0; j < range.Length; j++ ) rigid[j] = new RigidVertex( range[j], bind, checked((byte)bone) );
					mesh.CreateVertexBuffer<RigidVertex>( rigid.Length, rigid );
				}
				mesh.CreateIndexBuffer( indices.Length, indices );
				var bounds = BBox.FromPositionAndSize( range[0].Position, 0 );
				foreach ( var vertex in range ) bounds = bounds.AddPoint( vertex.Position );
				mesh.Bounds = bone < 0 ? bounds : bounds.Transform( bind );
				builder.AddMesh( mesh );
			}
			if ( bone >= 0 ) return builder;
			bool hasShapes = physics.Size > 0 && AddPhysics( builder, UnrealMeshPhysics.Read( stream, package, physics ), scale );
			if ( source.CollisionIndices.Length > 0 )
			{
				var positions = Array.ConvertAll( vertices, v => v.Position );
				if ( hasShapes ) builder.AddTraceMesh( positions, source.CollisionIndices );
				else builder.AddCollisionMesh( positions, source.CollisionIndices );
			}
			return builder;
		}
	}
}
