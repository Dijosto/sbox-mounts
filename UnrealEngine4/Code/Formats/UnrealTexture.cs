using System;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// A cooked texture: its pixel format and mip chain, largest first. The large mips usually sit
/// in the .ubulk so the game can stream them.
/// </summary>
internal sealed class UnrealTexture
{
	internal readonly record struct Mip( int Width, int Height, int Size, int Offset, bool Bulk );

	readonly UnrealPackage package;

	public UnrealProperties Properties { get; }
	public int Width { get; }
	public int Height { get; }

	/// <summary>
	/// The number of images: six for a cube.
	/// </summary>
	public int Slices { get; }

	/// <summary>
	/// Unreal's name for the pixel format, such as PF_DXT5.
	/// </summary>
	public string Format { get; }
	public Mip[] Mips { get; } = [];

	/// <summary>
	/// Colour textures are sRGB unless they say otherwise.
	/// </summary>
	public bool Srgb => Properties.Bool( "SRGB", true );

	public UnrealTexture( UnrealExport export )
	{
		package = export.Package;
		var reader = export.Open();
		Properties = UnrealProperties.Read( reader );
		if ( reader.ReadBool32() ) reader.Skip( 16 ); // Object GUID
		reader.Skip( 2 + 2 ); // Strip flags of the texture and of its 2D or cube class
		if ( !reader.ReadBool32() ) throw new InvalidDataException( "The texture isn't cooked." );

		// One block per platform format, ended by None. Only the first is wanted.
		if ( reader.ReadName() == "None" ) return;
		reader.Skip( 4 ); // Offset past this format
		Width = reader.ReadInt32();
		Height = reader.ReadInt32();
		Slices = reader.ReadInt32();
		Format = reader.ReadString();
		reader.Skip( 4 ); // First mip
		Mips = new Mip[reader.ReadInt32()];
		for ( int i = 0; i < Mips.Length; i++ )
		{
			reader.Skip( 4 ); // Cooked
			uint flags = reader.ReadUInt32();
			reader.Skip( 4 ); // Element count
			int size = reader.ReadInt32();
			long offset = reader.ReadInt64();
			bool bulk = (flags & 0x100) != 0;
			// Offsets into the .ubulk count from where it would sit after the header and exports.
			if ( bulk ) offset += package.BulkOffset;
			else
			{
				// Stored right here, or after all the exports.
				bool inline = (flags & 0x40) != 0 || (flags & 0x01) == 0;
				offset = inline ? reader.Position : offset + package.BulkOffset - package.HeaderSize;
				if ( inline ) reader.Skip( size );
			}
			Mips[i] = new Mip( reader.ReadInt32(), reader.ReadInt32(), size, (int)offset, bulk );
		}
	}

	/// <summary>
	/// A mip's data, in the texture's pixel format.
	/// </summary>
	public ReadOnlySpan<byte> Read( Mip mip )
	{
		var source = mip.Bulk ? package.BulkData : package.ExportData;
		if ( source is null || mip.Offset + mip.Size > source.Length ) throw new InvalidDataException( "The mip's data is missing." );
		return source.AsSpan( mip.Offset, mip.Size );
	}
}
