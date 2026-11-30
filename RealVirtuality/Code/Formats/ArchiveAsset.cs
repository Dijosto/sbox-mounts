namespace RealVirtuality;

/// <summary>
/// A file inside a PBO, read from the archive on demand.
/// </summary>
internal sealed record ArchiveAsset( BaseFileSystem Files, string Archive, PboEntry Entry )
{
	const uint MaxSize = 256 * 1024 * 1024;

	public ResourceFlags ModelFlags { get; init; }

	/// <summary>
	/// CorePatch replaces some files with zero-byte entries.
	/// </summary>
	public bool IsEmpty => Entry.StoredSize == 0;

	void Validate()
	{
		if ( Entry.Method != 0 || Entry.StoredSize > MaxSize )
			throw new InvalidDataException( $"Unsupported PBO entry {Archive}/{Entry.Name}." );
	}

	public Stream OpenRead()
	{
		Validate();

		var archive = Files.OpenRead( Archive );
		try
		{
			return new PboEntryStream( archive, Entry );
		}
		catch
		{
			archive.Dispose();
			throw;
		}
	}

	public byte[] Read()
	{
		Validate();

		using var stream = Files.OpenRead( Archive );
		stream.Position = Entry.Offset;
		var data = new byte[Entry.StoredSize];
		stream.ReadExactly( data, 0, data.Length );
		return data;
	}
}
