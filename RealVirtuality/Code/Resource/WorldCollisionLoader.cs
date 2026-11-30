using System.Threading;

namespace RealVirtuality;

/// <summary>
/// The static collision of one streaming cell as a model, or of a square block of cells for older scenes.
/// </summary>
internal sealed class WorldCollisionLoader( int east, int north, int width = 1 ) : ResourceLoader<RvGameMount>
{
	internal sealed record Prepared( ModelBuilder Builder, string[] Surfaces );
	Prepared staged;
	internal Model Built { get; private set; }

	// Enter the normal mount registration/cache path only after its CPU input is ready.
	internal Model Publish( Prepared prepared )
	{
		staged = prepared;
		try
		{
			return Model.Load( Path );
		}
		finally { staged = null; }
	}

	protected override object Load()
	{
		var prepared = staged ?? Prepare( ((WorldSceneLoader)Parent).Placements, CancellationToken.None );
		foreach ( var surface in prepared.Surfaces )
			prepared.Builder.AddSurface( Surface.FindByName( surface ) );
		return Built = prepared.Builder.Create();
	}

	protected override void Shutdown() => Built = null;

	internal Prepared Prepare( WorldPlacements world, CancellationToken cancellation )
	{
		var positions = new List<Vector3>();
		var indices = new List<int>();
		var builder = Model.Builder.WithName( Path );
		var surfaces = new Dictionary<string, byte>();
		var names = new List<string>();
		var materials = new List<byte>();
		byte SurfaceIndex( string name )
		{
			if ( surfaces.TryGetValue( name, out var index ) )
				return index;
			index = checked((byte)surfaces.Count);
			surfaces.Add( name, index );
			names.Add( name );
			return index;
		}
		for ( int y = 0; y < width; y++ )
			for ( int x = 0; x < width; x++ )
				foreach ( var solid in world.Solids( east + x, north + y, cancellation ) )
					foreach ( var mesh in solid.Meshes )
					{
						cancellation.ThrowIfCancellationRequested();
						int first = positions.Count;
						foreach ( var v in mesh.Positions )
							positions.Add( solid.Transform.PointToWorld( RvUtility.EnginePoint( v ) ) );
						foreach ( int i in mesh.Indices )
							indices.Add( first + i );
						int offset = materials.Count;
						byte fallback = SurfaceIndex( solid.Surface ?? "default" );
						materials.AddRange( Enumerable.Repeat( fallback, mesh.Indices.Length / 3 ) );
						foreach ( var section in mesh.Sections )
						{
							if ( Host.ImpactSurface( section.PhysicalSurface ) is not { } surface )
								continue;
							byte index = SurfaceIndex( surface );
							for ( int tri = section.First / 3; tri < section.End / 3; tri++ )
								materials[offset + tri] = index;
						}
					}
		RvUtility.ReverseTriangles( indices );
		cancellation.ThrowIfCancellationRequested();

		if ( indices.Count > 0 )
			builder.AddCollisionMesh( positions, indices, materials );

		for ( int y = 0; y < width; y++ )
			for ( int x = 0; x < width; x++ )
				foreach ( var trunk in world.Trunks( east + x, north + y ) )
					builder.AddCollisionCapsule( trunk.Base, trunk.Top, trunk.Radius );

		return new( builder, names.ToArray() );
	}
}
