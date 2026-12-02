using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// Builds a <see cref="WorldCell"/>: sectors are read in parallel, meshes decoded in parallel batches and built once
/// each on the main thread (models and materials can only be created there), then placed with ModelRenderers.
/// </summary>
internal sealed class WorldCellLoader( WorldCell cell ) : SceneLoader<GameMount>
{
	/// <summary>
	/// Meshes decoded at a time, bounding how much decoded mesh data waits to be built.
	/// </summary>
	const int DecodeBatch = 128;

	public override string Title => cell.Title;

	protected override void BuildScene()
	{
		var contents = ReadSectors();
		var models = LoadModels( contents.SelectMany( c => c.Meshes ).Select( p => p.Mesh ) );

		var sky = new GameObject( true, "Sky" ) { WorldRotation = Rotation.From( 50, 135, 0 ) };
		sky.AddComponent<DirectionalLight>();
		sky.AddComponent<AmbientLight>().Color = new Color( 0.5f, 0.5f, 0.55f );

		foreach ( var content in contents )
		{
			if ( content.Meshes.Count == 0 && content.Lights.Count == 0 ) continue;

			var parent = new GameObject( true, content.Name );
			foreach ( var placement in content.Meshes )
			{
				if ( models.GetValueOrDefault( placement.Mesh.Hash ) is not { IsError: false } model ) continue;

				var go = new GameObject( parent, true, ObjectName( placement.Mesh ) ) { WorldTransform = placement.Transform };
				go.AddComponent<ModelRenderer>().Model = model;
			}

			foreach ( var light in content.Lights )
				WorldLights.Create( parent, light );
		}
	}

	List<SectorContent> ReadSectors()
	{
		var contents = new SectorContent[cell.Sectors.Count];
		Sandbox.Utility.Parallel.For( 0, contents.Length, i =>
		{
			var sector = cell.Sectors[i];
			try
			{
				contents[i] = SectorReader.Read( Host, sector, cell );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't read {sector.Sector}" );
			}
		} );

		return contents.OfType<SectorContent>().ToList();
	}

	Dictionary<ulong, Model> LoadModels( IEnumerable<RedResourceRef> meshes )
	{
		var unique = meshes.DistinctBy( m => m.Hash ).Where( m => Host.Archives.Contains( m.Hash ) ).ToList();
		var models = new Dictionary<ulong, Model>( unique.Count );

		// The scene keeps its models for good, so their shares are never given back
		var cache = Host.Models;
		for ( var start = 0; start < unique.Count; start += DecodeBatch )
		{
			var batch = unique.GetRange( start, Math.Min( DecodeBatch, unique.Count - start ) );
			var assets = new ModelAsset[batch.Count];
			Sandbox.Utility.Parallel.For( 0, batch.Count, i => assets[i] = cache.Acquire( batch[i] ) );

			for ( var i = 0; i < batch.Count; i++ )
				models[batch[i].Hash] = assets[i] is { } asset ? cache.Build( asset ) : null;
		}

		return models;
	}

	static string ObjectName( RedResourceRef mesh ) => mesh.Path is { } path ? System.IO.Path.GetFileNameWithoutExtension( path ) : $"{mesh.Hash:x16}";
}
