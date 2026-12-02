namespace Cyberpunk2077;

/// <summary>
/// The mount's materials: one per distinct <see cref="MaterialDescription"/>, however many meshes are drawn with it,
/// freed when its last user lets go. Main thread, like everything that creates materials.
/// </summary>
/// <remarks>
/// A material's textures aren't held here. Whoever acquires one holds shares of its textures in
/// <paramref name="textures"/> for as long, as <see cref="ModelCache"/> does for a model's.
/// </remarks>
internal sealed class MaterialCache( TextureCache textures )
{
	sealed class Entry( Material material, Texture gradient )
	{
		public Material Material { get; } = material;

		/// <summary>
		/// The lookup texture made for the material alone, if its description carries gradient pixels.
		/// </summary>
		public Texture Gradient { get; } = gradient;

		public int Users;
	}

	readonly Dictionary<MaterialDescription, Entry> _entries = [];

	/// <summary>
	/// Take a share of the material for a description, building it unless something else already uses it.
	/// </summary>
	public Material Acquire( MaterialDescription description )
	{
		lock ( _entries )
		{
			if ( !_entries.TryGetValue( description, out var entry ) )
			{
				var gradient = description.GradientPixels is { } pixels ? MaterialConverter.CreateGradient( pixels ) : null;
				_entries[description] = entry = new Entry( MaterialConverter.Build( textures, description, gradient ), gradient );
			}

			entry.Users++;
			return entry.Material;
		}
	}

	/// <summary>
	/// Give back a share. The material lets go of its textures with its last one.
	/// </summary>
	public void Release( MaterialDescription description )
	{
		lock ( _entries )
		{
			if ( !_entries.TryGetValue( description, out var entry ) || --entry.Users > 0 ) return;

			_entries.Remove( description );
			Free( description, entry );
		}
	}

	/// <summary>
	/// Free every material, whoever holds shares. Call when the mount shuts down.
	/// </summary>
	public void Clear()
	{
		lock ( _entries )
		{
			foreach ( var (description, entry) in _entries )
				Free( description, entry );

			_entries.Clear();
		}
	}

	static void Free( MaterialDescription description, Entry entry )
	{
		MaterialConverter.Unbind( entry.Material, description );
		entry.Gradient?.Dispose();
	}
}
