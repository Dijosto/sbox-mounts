using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converted resources shared between everything that references them, keyed by depot path hash.
/// Models, materials and textures are reached through these, not through the registered loaders,
/// so a map can use resources that aren't registered under a name.
/// </summary>
public sealed partial class GameMount
{
	readonly ConcurrentDictionary<ulong, Lazy<Texture>> _textures = new();
	readonly ConcurrentDictionary<ulong, Lazy<Material>> _materials = new();
	readonly ConcurrentDictionary<ulong, Lazy<Model>> _models = new();
	readonly ConcurrentDictionary<ulong, MeshConverter.DrawInfo> _modelDraws = new();

	/// <summary>
	/// Resources stored inside another file rather than in the archives, by path hash: proxy meshes carry their own
	/// baked textures. Registered when their container is read, since nothing else can find them.
	/// </summary>
	readonly ConcurrentDictionary<ulong, RedObject> _embedded = new();

	/// <summary>
	/// Parse a CR2W resource from the archives. Null if it doesn't exist.
	/// </summary>
	internal Cr2wFile OpenCr2w( RedResourceRef resource )
	{
		if ( resource is null || resource.IsEmpty || Archives?.ReadFile( resource.Hash ) is not { } data ) return null;

		return Cr2wFile.Read( data );
	}

	internal Cr2wFile OpenCr2w( string depotPath ) => OpenCr2w( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// The root object of a resource, from the archives or embedded in a file read earlier. Null if neither has it.
	/// </summary>
	internal RedObject OpenResource( RedResourceRef resource ) =>
		OpenCr2w( resource )?.Root ?? (resource is null ? null : _embedded.GetValueOrDefault( resource.Hash ));

	/// <summary>
	/// Make the resources embedded in <paramref name="file"/> available to <see cref="OpenResource"/>.
	/// </summary>
	internal void RegisterEmbedded( Cr2wFile file )
	{
		foreach ( var (hash, root) in file.EmbeddedFiles )
			_embedded.TryAdd( hash, root );
	}

	/// <summary>
	/// True if the archives have this resource, or a file read earlier embeds it.
	/// </summary>
	internal bool Exists( RedResourceRef resource ) =>
		resource is { IsEmpty: false } && Archives is not null && (Archives.Contains( resource.Hash ) || _embedded.ContainsKey( resource.Hash ));

	internal Texture GetTexture( RedResourceRef resource ) => Get( _textures, resource, r => TextureConverter.Load( this, r ) );

	internal Material GetMaterial( RedResourceRef resource ) => Get( _materials, resource, r => MaterialConverter.Load( this, r ) );

	internal Model GetModel( RedResourceRef resource ) => Get( _models, resource, r =>
	{
		var model = MeshConverter.Load( this, r, out var info );
		_modelDraws[r.Hash] = info;
		return model;
	} );

	/// <summary>
	/// How to draw a model from <see cref="GetModel(RedResourceRef)"/> directly. Null until it's converted.
	/// </summary>
	internal MeshConverter.DrawInfo GetModelDrawInfo( RedResourceRef resource ) => resource is null ? null : _modelDraws.GetValueOrDefault( resource.Hash );

	internal Texture GetTexture( string depotPath ) => GetTexture( RedResourceRef.FromPath( depotPath ) );

	internal Material GetMaterial( string depotPath ) => GetMaterial( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// True if this model has already been converted (or attempted), so prefetching it would be wasted.
	/// </summary>
	internal bool HasModel( RedResourceRef resource ) => resource is not null && _models.ContainsKey( resource.Hash );

	/// <summary>
	/// True if this texture has already been converted (or attempted), so prefetching it would be wasted.
	/// </summary>
	internal bool HasTexture( RedResourceRef resource ) => resource is not null && _textures.ContainsKey( resource.Hash );

	/// <summary>
	/// Forget a converted model, so it can be freed once nothing renders it. A later request converts it again.
	/// </summary>
	internal void ReleaseModel( ulong hash )
	{
		_models.TryRemove( hash, out _ );
		_modelDraws.TryRemove( hash, out _ );
	}

	internal Model GetModel( string depotPath ) => GetModel( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// Convert once per resource, even when several threads ask at the same time. A failed conversion is
	/// logged and cached as null, so a broken resource isn't retried for every reference to it.
	/// </summary>
	T Get<T>( ConcurrentDictionary<ulong, Lazy<T>> cache, RedResourceRef resource, Func<RedResourceRef, T> convert ) where T : class
	{
		if ( !Exists( resource ) ) return null;

		return cache.GetOrAdd( resource.Hash, _ => new Lazy<T>( () =>
		{
			try
			{
				return convert( resource );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Couldn't convert {resource}" );
				return null;
			}
		} ) ).Value;
	}

	void ClearAssetCache()
	{
		_textures.Clear();
		_materials.Clear();
		_models.Clear();
		_modelDraws.Clear();
		_embedded.Clear();
		MeshConverter.ClearPrefetched( this );
		TextureConverter.ClearPrefetched( this );
		MaterialConverter.ClearCache();
	}
}
