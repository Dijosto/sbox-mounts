using System;
using System.Text;

namespace Source1;

internal partial class BspFile
{
	public List<MapEntity> Entities { get; private set; } = [];

	internal static List<MapEntity> ReadMapEntities( Stream bsp, BspHeader header, Stream patch ) => ReadEntities( ReadMapEntityLump( bsp, header, patch ) );

	/// <summary>
	/// The raw entity lump, or the entity patch's when it has one.
	/// </summary>
	internal static byte[] ReadMapEntityLump( Stream bsp, BspHeader header, Stream patch )
	{
		if ( patch is not null )
		{
			using var reader = new BinaryReader( patch, Encoding.UTF8, leaveOpen: true );
			var offset = reader.ReadInt32();
			var id = reader.ReadInt32();
			var version = reader.ReadInt32();
			var length = reader.ReadInt32();
			if ( id == 0 )
			{
				if ( offset < 20 || length < 0 || (long)offset + length > patch.Length )
					throw new InvalidDataException( "Invalid BSP entity patch bounds." );
				return ReadRaw( patch, 0, (offset, length, version, 0) );
			}
		}
		return ReadRaw( bsp, header.Start, header.Lumps[0] );
	}

	internal static List<MapEntity> ReadEntities( byte[] data )
	{
		var text = EntityText( data );
		var reader = new EntityReader( text );
		var result = new List<MapEntity>();
		while ( reader.TryReadEntityStart() )
		{
			var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var entries = new List<KeyValuePair<string, string>>();
			while ( reader.TryReadKeyValue( out var key, out var value ) )
			{
				var k = Encoding.UTF8.GetString( text[key] );
				var v = Encoding.UTF8.GetString( text[value] );
				values[k] = v;
				entries.Add( new( k, v ) );
			}

			result.Add( new MapEntity( values, entries ) );
		}

		return result;
	}

	/// <summary>
	/// The texture of each infodecal and info_projecteddecal, without building the entities.
	/// Rejects the same lumps <see cref="ReadEntities"/> does.
	/// </summary>
	internal static List<string> ReadDecalTextures( byte[] data )
	{
		var text = EntityText( data );
		var reader = new EntityReader( text );
		var result = new List<string>();
		while ( reader.TryReadEntityStart() )
		{
			Range? className = null;
			Range? texture = null;
			while ( reader.TryReadKeyValue( out var key, out var value ) )
			{
				if ( Ascii.EqualsIgnoreCase( text[key], "classname"u8 ) )
					className = value;
				else if ( Ascii.EqualsIgnoreCase( text[key], "texture"u8 ) )
					texture = value;
			}

			if ( className is not { } c || texture is not { } t ) continue;
			if ( !text[c].SequenceEqual( "infodecal"u8 ) && !text[c].SequenceEqual( "info_projecteddecal"u8 ) ) continue;

			var name = Encoding.UTF8.GetString( text[t] );
			if ( !string.IsNullOrWhiteSpace( name ) )
				result.Add( name );
		}

		return result;
	}

	/// <summary>
	/// The lump without its trailing nulls.
	/// </summary>
	static ReadOnlySpan<byte> EntityText( byte[] data ) => data.AsSpan().TrimEnd( (byte)0 );
}

/// <summary>
/// Reads the entity lump's tokens as ranges of its UTF-8 bytes, so only the values kept get decoded.
/// </summary>
internal ref struct EntityReader( ReadOnlySpan<byte> text )
{
	private readonly ReadOnlySpan<byte> text = text;
	private int position;

	/// <summary>
	/// Reads the '{' that opens the next entity. False at the end of the lump.
	/// </summary>
	public bool TryReadEntityStart()
	{
		if ( !TryRead( out var token, out var structural ) )
			return false;
		if ( !structural || text[token][0] != '{' )
			throw new InvalidDataException( "BSP entity must start with '{'." );
		return true;
	}

	/// <summary>
	/// Reads the entity's next key and value. False at its closing '}'.
	/// </summary>
	public bool TryReadKeyValue( out Range key, out Range value )
	{
		value = default;
		if ( !TryRead( out key, out var structural ) )
			throw new InvalidDataException( "Unterminated BSP entity." );
		if ( structural && text[key][0] == '}' )
			return false;
		if ( structural || !TryRead( out value, out structural ) || structural )
			throw new InvalidDataException( "BSP entity must contain key/value pairs." );
		return true;
	}

	private bool TryRead( out Range token, out bool structural )
	{
		token = default;
		structural = false;
		while ( position < text.Length )
		{
			if ( IsWhiteSpace( text[position] ) )
			{
				position++;
				continue;
			}

			if ( text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/' )
			{
				while ( position < text.Length && text[position] != '\n' )
				{
					if ( text[position++] == 0 )
						throw new InvalidDataException( "Unexpected null in a BSP entity comment." );
				}

				continue;
			}

			break;
		}

		if ( position == text.Length )
			return false;
		var first = text[position++];
		if ( first == 0 )
			throw new InvalidDataException( "Unexpected null in a BSP entity token." );
		if ( first is (byte)'{' or (byte)'}' )
		{
			token = (position - 1)..position;
			structural = true;
			return true;
		}

		if ( first != '"' )
		{
			var start = position - 1;
			while ( position < text.Length && !IsWhiteSpace( text[position] ) && text[position] is not (byte)'{' and not (byte)'}' )
			{
				if ( text[position++] == 0 )
					throw new InvalidDataException( "Unexpected null in a BSP entity token." );
			}

			token = start..position;
			return true;
		}

		var segmentStart = position;
		while ( position < text.Length )
		{
			var c = text[position++];
			if ( c == '"' )
			{
				token = segmentStart..(position - 1);
				return true;
			}

			if ( c == 0 )
				throw new InvalidDataException( "Unexpected null in a BSP entity value." );
		}

		throw new InvalidDataException( "Unterminated quoted BSP entity value." );
	}

	/// <summary>
	/// ASCII whitespace. Bytes of multi-byte UTF-8 characters never are.
	/// </summary>
	private static bool IsWhiteSpace( byte b ) => b < 0x80 && char.IsWhiteSpace( (char)b );
}
