using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// A share of a model on its way from a mesh to the scene: decoded on a worker thread, along with the textures its
/// materials sample, then built on the main thread by <see cref="ModelCache.Build"/>.
/// </summary>
internal sealed class ModelAsset
{
	internal readonly object Lock = new();
	internal readonly List<ulong> Textures = [];
	internal readonly List<MaterialDescription> Materials = [];
	internal MeshConverter.MeshDescription Description;
	internal ulong Key;
	internal int Users;
	internal bool DecodeStarted;

	/// <summary>
	/// The built model. Null until it's built, and for a mesh that couldn't be converted.
	/// </summary>
	public Model Model { get; internal set; }

	/// <summary>
	/// How to draw the model's copies directly. Null for a mesh that couldn't be decoded.
	/// </summary>
	public MeshConverter.DrawInfo Draw { get; internal set; }
}

/// <summary>
/// The mount's models, shared by everything that places them. A model is freed when its last user lets go, along with
/// the materials and textures only it used, so memory follows what's streamed in.
/// </summary>
/// <remarks>
/// Users are counted: every asset from <see cref="Acquire"/> or <see cref="Hold"/> is paired with a
/// <see cref="Release"/>, built or not. Models handed out of the mount are acquired and never released.
/// </remarks>
internal sealed class ModelCache( GameMount mount, MaterialCache materials, TextureCache textures )
{
	readonly Dictionary<ulong, ModelAsset> _assets = [];

	/// <summary>
	/// Mesh resources with a model in use.
	/// </summary>
	public int Count
	{
		get
		{
			lock ( _assets )
				return _assets.Count;
		}
	}

	/// <summary>
	/// Any thread. Take a share of a mesh resource's model, decoding the mesh and its textures now unless that's been
	/// done. Null, and nothing to release, if the mesh isn't in the archives.
	/// </summary>
	public ModelAsset Acquire( RedResourceRef mesh )
	{
		if ( mesh is null || mesh.IsEmpty || mount.Archives?.Contains( mesh.Hash ) != true ) return null;

		ModelAsset asset;
		lock ( _assets )
		{
			if ( !_assets.TryGetValue( mesh.Hash, out asset ) )
				_assets[mesh.Hash] = asset = new ModelAsset { Key = mesh.Hash };

			asset.Users++;
		}

		Decode( asset, mesh );
		return asset;
	}

	/// <summary>
	/// Any thread. A model of the caller's own, for a mesh it decoded itself (posed, or embedded in another file).
	/// Its textures are decoded now.
	/// </summary>
	public ModelAsset Hold( MeshConverter.MeshDescription description )
	{
		var asset = new ModelAsset { Users = 1, DecodeStarted = true };
		Attach( asset, description );
		return asset;
	}

	/// <summary>
	/// Main thread. The asset's model, built on first use. Null if the mesh couldn't be converted.
	/// </summary>
	public Model Build( ModelAsset asset )
	{
		if ( asset.Description is not { } description ) return asset.Model;

		// The decoded mesh has done its job either way: a model that fails to build isn't tried again
		asset.Description = null;

		try
		{
			asset.Model = MeshConverter.Build( materials, description, asset.Materials );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build {description.Name}" );
		}

		return asset.Model;
	}

	/// <summary>
	/// Main thread. Give back a share. With its last one the model lets go of its materials and textures; the engine
	/// frees the model itself once nothing draws it.
	/// </summary>
	public void Release( ModelAsset asset )
	{
		lock ( _assets )
		{
			if ( --asset.Users > 0 ) return;

			if ( _assets.GetValueOrDefault( asset.Key ) == asset )
				_assets.Remove( asset.Key );
		}

		foreach ( var material in asset.Materials )
			materials.Release( material );

		foreach ( var texture in asset.Textures )
			textures.Release( texture );

		asset.Materials.Clear();
		asset.Textures.Clear();
		asset.Description = null;
		asset.Model = null;
	}

	/// <summary>
	/// Decodes once: a second caller waits for the first, then finds it done. A failure is logged and leaves the asset
	/// without a model, so a broken mesh isn't retried for every placement of it.
	/// </summary>
	void Decode( ModelAsset asset, RedResourceRef mesh )
	{
		lock ( asset.Lock )
		{
			if ( asset.DecodeStarted ) return;
			asset.DecodeStarted = true;

			try
			{
				var file = mount.OpenCr2w( mesh ) ?? throw new FileNotFoundException( $"Mesh {mesh} isn't in the archives." );

				// Proxies embed their baked textures and masks, which can only be decoded while the mesh is open
				mount.RegisterEmbedded( file );
				try
				{
					Attach( asset, MeshConverter.Describe( mount, file.Root, mesh ) );
				}
				finally
				{
					mount.UnregisterEmbedded( file );
				}
			}
			catch ( Exception ) when ( mount.Archives is null )
			{
				// The mount shut down under a read that was still running: nothing will use what it was decoding
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't convert {mesh}" );
			}
		}
	}

	/// <summary>
	/// Give an asset its decoded mesh, taking shares of the textures it will be drawn with.
	/// </summary>
	void Attach( ModelAsset asset, MeshConverter.MeshDescription description )
	{
		foreach ( var texture in description.Textures )
		{
			if ( textures.Acquire( texture ) )
				asset.Textures.Add( texture.Hash );
		}

		foreach ( var mask in description.Masks )
		{
			textures.Acquire( mask );
			asset.Textures.Add( mask.Key );
		}

		asset.Draw = MeshConverter.DrawInfoFor( description );
		asset.Description = description;
	}
}
