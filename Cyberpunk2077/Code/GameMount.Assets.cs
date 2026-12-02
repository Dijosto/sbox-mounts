using Cyberpunk2077.Red;
using System.Collections.Concurrent;

namespace Cyberpunk2077;

/// <summary>
/// Converted resources shared between everything that references them, keyed by depot path hash.
/// Models, materials and textures are reached through these, not through the registered loaders,
/// so a map can use resources that aren't registered under a name.
/// </summary>
/// <remarks>
/// The city streamer takes shares of what it draws and gives them back as the camera moves on, so memory follows the
/// camera (<see cref="Models"/>). Resources handed out of the mount, to a loader or a scene it builds, are kept until
/// the mount shuts down instead: nothing says when their users are done with them.
/// </remarks>
public sealed partial class GameMount
{
	/// <summary>
	/// Resources stored inside another file rather than in the archives, by path hash, and how many open files embed
	/// each: proxy meshes carry their own baked textures. Only there while their container is being read, since
	/// nothing else can find them. Looked up from every decoding thread at once; only changes take the lock.
	/// </summary>
	readonly ConcurrentDictionary<ulong, (RedObject Root, int Files)> _embedded = new();

	internal TextureCache Textures { get; private set; }

	internal MaterialCache Materials { get; private set; }

	/// <summary>
	/// Replaced whenever the mount mounts or shuts down, which frees everything the last one held: shares of its
	/// models can still be released, but are worth nothing.
	/// </summary>
	internal ModelCache Models { get; private set; }

	/// <summary>
	/// Night City's collision meshes. Replaced along with <see cref="Models"/>.
	/// </summary>
	internal CollisionCache Collision { get; private set; }

	public GameMount() => CreateAssetCaches();

	/// <summary>
	/// Parse a CR2W resource from the archives. Null if it doesn't exist. Its buffers stay in the archive until they're
	/// read: many are never needed, and the big ones can be read straight into scratch memory.
	/// </summary>
	internal Cr2wFile OpenCr2w( RedResourceRef resource )
	{
		if ( resource is null || resource.IsEmpty || Archives is not { } archives ) return null;
		if ( archives.ReadSegment( resource.Hash, 0 ) is not { } head ) return null;

		return Cr2wFile.Read( head, ( offset, storedSize, size ) =>
		{
			if ( archives.FindSegment( resource.Hash, offset, storedSize ) is not { } segment || segment.Size != size ) return null;

			return new RedBuffer( segment.Size, destination => archives.Read( segment, destination.AsSpan( 0, segment.Size ) ) );
		} );
	}

	internal Cr2wFile OpenCr2w( string depotPath ) => OpenCr2w( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// The root object of a resource, from the archives or embedded in a file that's open. Null if neither has it.
	/// </summary>
	internal RedObject OpenResource( RedResourceRef resource ) =>
		OpenCr2w( resource )?.Root ?? (resource is null ? null : _embedded.GetValueOrDefault( resource.Hash ).Root);

	/// <summary>
	/// Make the resources embedded in <paramref name="file"/> available to <see cref="OpenResource"/>, until a
	/// matching <see cref="UnregisterEmbedded"/>.
	/// </summary>
	internal void RegisterEmbedded( Cr2wFile file )
	{
		lock ( _embedded )
		{
			foreach ( var (hash, root) in file.EmbeddedFiles )
			{
				var entry = _embedded.GetValueOrDefault( hash );
				_embedded[hash] = (entry.Root ?? root, entry.Files + 1);
			}
		}
	}

	internal void UnregisterEmbedded( Cr2wFile file )
	{
		lock ( _embedded )
		{
			foreach ( var (hash, _) in file.EmbeddedFiles )
			{
				if ( !_embedded.TryGetValue( hash, out var entry ) ) continue;

				if ( entry.Files > 1 )
					_embedded[hash] = (entry.Root, entry.Files - 1);
				else
					_embedded.TryRemove( hash, out _ );
			}
		}
	}

	/// <summary>
	/// True if the archives have this resource, or a file that's open embeds it.
	/// </summary>
	internal bool Exists( RedResourceRef resource ) =>
		resource is { IsEmpty: false } && Archives is { } archives && (archives.Contains( resource.Hash ) || _embedded.ContainsKey( resource.Hash ));

	/// <summary>
	/// A texture to hand out of the mount. Null if it's missing or unreadable.
	/// </summary>
	internal Texture GetTexture( RedResourceRef resource ) => Textures.Acquire( resource ) ? Textures.Get( resource.Hash ) : null;

	internal Texture GetTexture( string depotPath ) => GetTexture( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// A material to hand out of the mount. Null if it's missing or unreadable.
	/// </summary>
	internal Material GetMaterial( RedResourceRef resource )
	{
		if ( !Exists( resource ) ) return null;

		try
		{
			return KeepMaterial( MaterialConverter.Describe( this, resource ) );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't convert {resource}" );
			return null;
		}
	}

	internal Material GetMaterial( string depotPath ) => GetMaterial( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// The material for a description, to hand out of the mount with its textures.
	/// </summary>
	internal Material KeepMaterial( MaterialDescription description )
	{
		foreach ( var texture in description.Textures() )
			Textures.Acquire( texture );

		if ( description.Multilayer?.Mask is { } mask )
			Textures.Acquire( mask );

		return Materials.Acquire( description );
	}

	/// <summary>
	/// A model to hand out of the mount. Null if it's missing or unreadable. Decoding it, the slow part, can be done
	/// ahead on any thread by taking a share from <see cref="Models"/>.
	/// </summary>
	internal Model GetModel( RedResourceRef resource ) => Models.Acquire( resource ) is { } asset ? Models.Build( asset ) : null;

	internal Model GetModel( string depotPath ) => GetModel( RedResourceRef.FromPath( depotPath ) );

	/// <summary>
	/// Free everything converted so far and start over.
	/// </summary>
	void ClearAssetCache()
	{
		Materials.Clear();
		Textures.Clear();
		CreateAssetCaches();

		_embedded.Clear();
		MaterialConverter.ClearCache();
	}

	void CreateAssetCaches()
	{
		Textures = new TextureCache( this );
		Materials = new MaterialCache( Textures );
		Models = new ModelCache( this, Materials, Textures );
		Collision = new CollisionCache( this );
	}
}
