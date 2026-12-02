using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// The mount's textures, shared by everything drawn with them. A texture is decoded on the thread that first asks for
/// it, uploaded on the main thread when a material first samples it, and freed when its last user lets go, so video
/// memory only holds what the streamed part of the city needs.
/// </summary>
/// <remarks>
/// Users are counted: every <see cref="Acquire(RedResourceRef)"/> that returns true is paired with a
/// <see cref="Release"/>. Textures handed out of the mount are acquired and never released.
/// </remarks>
internal sealed class TextureCache( GameMount mount )
{
	sealed class Entry( string name, Func<DecodedTexture> decode )
	{
		readonly object _lock = new();
		DecodedTexture _decoded;
		Texture _texture;
		bool _decodeStarted;

		public int Users;

		public string Name => name;

		/// <summary>
		/// Decodes once: a second caller waits for the first, then finds it done. A failure leaves the texture
		/// missing, so a broken resource isn't retried for every reference to it.
		/// </summary>
		public void Decode()
		{
			lock ( _lock )
			{
				if ( _decodeStarted ) return;
				_decodeStarted = true;
				_decoded = decode();
			}
		}

		public Texture Upload()
		{
			lock ( _lock )
			{
				if ( _decoded is { } decoded )
				{
					_decoded = null;
					_texture = decoded.Upload( name );
				}

				return _texture;
			}
		}

		public void Free()
		{
			lock ( _lock )
			{
				_texture?.Dispose();
				_texture = null;
				_decoded = null;
			}
		}
	}

	readonly Dictionary<ulong, Entry> _entries = [];

	/// <summary>
	/// Textures in use.
	/// </summary>
	public int Count
	{
		get
		{
			lock ( _entries )
				return _entries.Count;
		}
	}

	/// <summary>
	/// Any thread. Take a share of a texture resource, decoding it now unless that's been done. False, and nothing to
	/// release, if the texture is neither in the archives nor embedded in a file being read.
	/// </summary>
	public bool Acquire( RedResourceRef texture )
	{
		if ( texture is null || texture.IsEmpty ) return false;

		// A texture embedded in a mesh outlives the read of that mesh: once held it's there, wherever it came from
		return Acquire( texture.Hash, texture.ToString(), () => TextureConverter.Decode( mount, texture ), create: mount.Exists( texture ) );
	}

	/// <summary>
	/// Any thread. Take a share of a multilayered material's mask array, building it now unless that's been done.
	/// </summary>
	public void Acquire( MultilayerMaskTexture mask ) => Acquire( mask.Key, mask.Name, () => mask.Decode( mount ), create: true );

	bool Acquire( ulong key, string name, Func<DecodedTexture> decode, bool create )
	{
		Entry entry;
		lock ( _entries )
		{
			if ( !_entries.TryGetValue( key, out entry ) )
			{
				if ( !create ) return false;

				_entries[key] = entry = new Entry( name, decode );
			}

			entry.Users++;
		}

		try
		{
			entry.Decode();
		}
		catch ( Exception ) when ( mount.Archives is null )
		{
			// The mount shut down under a read that was still running: nothing will use what it was decoding
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't convert {entry.Name}" );
		}

		return true;
	}

	/// <summary>
	/// Main thread. A texture someone holds a share of, uploaded on first use. Null if nobody does, or it couldn't be
	/// decoded.
	/// </summary>
	public Texture Get( ulong key )
	{
		Entry entry;
		lock ( _entries )
		{
			if ( !_entries.TryGetValue( key, out entry ) ) return null;
		}

		return entry.Upload();
	}

	/// <summary>
	/// Give back a share. The texture is freed with its last one.
	/// </summary>
	public void Release( ulong key )
	{
		Entry entry;
		lock ( _entries )
		{
			if ( !_entries.TryGetValue( key, out entry ) || --entry.Users > 0 ) return;

			_entries.Remove( key );
		}

		entry.Free();
	}

	/// <summary>
	/// Free every texture, whoever holds shares. Call when the mount shuts down.
	/// </summary>
	public void Clear()
	{
		Entry[] entries;
		lock ( _entries )
		{
			entries = [.. _entries.Values];
			_entries.Clear();
		}

		foreach ( var entry in entries )
			entry.Free();
	}
}
