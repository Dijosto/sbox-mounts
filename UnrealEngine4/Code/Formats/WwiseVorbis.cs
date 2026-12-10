using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// Wwise's Vorbis: a Vorbis stream with its headers pared down and its codebooks left out, to be found in a
/// library every game shares. This puts back what was taken out and wraps the stream as Ogg.
/// </summary>
static class WwiseVorbis
{
	/// <summary>
	/// Turns a Wwise sound into an Ogg Vorbis file, or returns null if it isn't Vorbis as the game's banks keep it.
	/// </summary>
	public static byte[] ToOgg( ReadOnlySpan<byte> file, byte[] library )
	{
		if ( file.Length < 12 || !file[..4].SequenceEqual( "RIFF"u8 ) || !file.Slice( 8, 4 ).SequenceEqual( "WAVE"u8 ) ) return null;
		int format = -1, formatSize = 0, data = -1, dataSize = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			int size = (int)U32( file, at + 4 );
			if ( file.Slice( at, 4 ).SequenceEqual( "fmt "u8 ) ) (format, formatSize) = (at + 8, size);
			if ( file.Slice( at, 4 ).SequenceEqual( "data"u8 ) ) (data, dataSize) = (at + 8, Math.Min( size, file.Length - at - 8 ));
			at += 8 + size + (size & 1);
		}

		// The one layout the game's banks use: the stream's own details ride in the format chunk.
		if ( format < 0 || data < 0 || formatSize != 0x42 || U16( file, format ) != 0xFFFF ) return null;
		int channels = U16( file, format + 2 );
		uint rate = U32( file, format + 4 ), averageBytes = U32( file, format + 8 );
		int details = format + 0x18;
		uint samples = U32( file, details );
		uint signal = U32( file, details + 4 );
		bool pared = signal is not (0x4A or 0x4B or 0x69 or 0x70);
		int setupAt = data + (int)U32( file, details + 0x10 ), audioAt = data + (int)U32( file, details + 0x14 );
		int smallPower = file[details + 0x28], largePower = file[details + 0x29];
		int end = data + dataSize;

		var pages = new OggWriter( U32( file, details + 0x24 ) );

		// The identification header.
		var id = new BitWriter();
		Header( id, 1 );
		id.Write( 0, 32 );
		id.Write( (uint)channels, 8 );
		id.Write( rate, 32 );
		id.Write( 0, 32 );
		id.Write( averageBytes * 8, 32 );
		id.Write( 0, 32 );
		id.Write( (uint)smallPower, 4 );
		id.Write( (uint)largePower, 4 );
		id.Write( 1, 1 );
		pages.Packet( id.ToArray(), 0 );
		pages.Flush();

		// The comment header: who made the stream, and nothing more.
		var comment = new BitWriter();
		Header( comment, 3 );
		var vendor = "Wwise"u8;
		comment.Write( (uint)vendor.Length, 32 );
		foreach ( byte letter in vendor ) comment.Write( letter, 8 );
		comment.Write( 0, 32 );
		comment.Write( 1, 1 );
		pages.Packet( comment.ToArray(), 0 );

		// The setup header, rebuilt from the pared one.
		int setupSize = U16( file, setupAt );
		var from = new BitReader( file.Slice( setupAt + 2, setupSize ) );
		var setup = new BitWriter();
		Header( setup, 5 );
		uint books = from.Read( 8 ) + 1;
		setup.Write( books - 1, 8 );
		for ( int i = 0; i < books; i++ ) Codebook( library, (int)from.Read( 10 ), setup );

		// One placeholder for the time transforms Vorbis never used.
		setup.Write( 0, 6 );
		setup.Write( 0, 16 );

		uint floors = from.Read( 6 ) + 1;
		setup.Write( floors - 1, 6 );
		for ( int i = 0; i < floors; i++ )
		{
			setup.Write( 1, 16 );
			uint partitions = Copy( ref from, setup, 5 );
			var classes = new uint[partitions];
			uint highest = 0;
			for ( int j = 0; j < partitions; j++ )
			{
				classes[j] = Copy( ref from, setup, 4 );
				highest = Math.Max( highest, classes[j] );
			}
			var dimensions = new uint[highest + 1];
			for ( int j = 0; j <= highest; j++ )
			{
				dimensions[j] = Copy( ref from, setup, 3 ) + 1;
				int subclasses = (int)Copy( ref from, setup, 2 );
				if ( subclasses != 0 ) Copy( ref from, setup, 8 );
				for ( int k = 0; k < 1 << subclasses; k++ ) Copy( ref from, setup, 8 );
			}
			Copy( ref from, setup, 2 );
			int range = (int)Copy( ref from, setup, 4 );
			for ( int j = 0; j < partitions; j++ )
				for ( int k = 0; k < dimensions[classes[j]]; k++ ) Copy( ref from, setup, range );
		}

		uint residues = Copy( ref from, setup, 6 ) + 1;
		for ( int i = 0; i < residues; i++ )
		{
			setup.Write( from.Read( 2 ), 16 );
			Copy( ref from, setup, 24 );
			Copy( ref from, setup, 24 );
			Copy( ref from, setup, 24 );
			uint classifications = Copy( ref from, setup, 6 ) + 1;
			Copy( ref from, setup, 8 );
			var cascade = new uint[classifications];
			for ( int j = 0; j < classifications; j++ )
			{
				uint low = Copy( ref from, setup, 3 ), high = 0;
				if ( Copy( ref from, setup, 1 ) != 0 ) high = Copy( ref from, setup, 5 );
				cascade[j] = high * 8 + low;
			}
			for ( int j = 0; j < classifications; j++ )
				for ( int k = 0; k < 8; k++ )
					if ( (cascade[j] & (1u << k)) != 0 ) Copy( ref from, setup, 8 );
		}

		uint mappings = Copy( ref from, setup, 6 ) + 1;
		for ( int i = 0; i < mappings; i++ )
		{
			setup.Write( 0, 16 );
			uint submaps = 1;
			if ( Copy( ref from, setup, 1 ) != 0 ) submaps = Copy( ref from, setup, 4 ) + 1;
			if ( Copy( ref from, setup, 1 ) != 0 )
			{
				uint steps = Copy( ref from, setup, 8 ) + 1;
				int bits = Log( (uint)channels - 1 );
				for ( int j = 0; j < steps; j++ )
				{
					Copy( ref from, setup, bits );
					Copy( ref from, setup, bits );
				}
			}
			if ( Copy( ref from, setup, 2 ) != 0 ) throw new InvalidDataException( "Vorbis mapping has its reserved bits set." );
			if ( submaps > 1 )
				for ( int j = 0; j < channels; j++ ) Copy( ref from, setup, 4 );
			for ( int j = 0; j < submaps; j++ )
			{
				Copy( ref from, setup, 8 );
				Copy( ref from, setup, 8 );
				Copy( ref from, setup, 8 );
			}
		}

		uint modes = Copy( ref from, setup, 6 ) + 1;
		var longBlock = new bool[modes];
		int modeBits = Log( modes - 1 );
		for ( int i = 0; i < modes; i++ )
		{
			longBlock[i] = Copy( ref from, setup, 1 ) != 0;
			setup.Write( 0, 16 );
			setup.Write( 0, 16 );
			Copy( ref from, setup, 8 );
		}
		setup.Write( 1, 1 );
		pages.Packet( setup.ToArray(), 0 );
		pages.Flush();

		// The sound itself. A packet pared down lost its first bit and, where its block is a long one, the two
		// that say what kind its neighbours are: those are worked out again from the packets either side.
		int small = 1 << smallPower, large = 1 << largePower;
		long position = 0;
		int before = 0;
		bool previousLong = false;
		for ( int at = audioAt; at + 2 <= end; )
		{
			int size = U16( file, at );
			int body = at + 2, next = body + size;
			if ( next > end ) break;
			if ( size == 0 )
			{
				at = next;
				continue;
			}

			var packet = new BitWriter();
			bool isLong;
			if ( pared )
			{
				var bits = new BitReader( file.Slice( body, size ) );
				packet.Write( 0, 1 );
				uint mode = bits.Read( modeBits );
				packet.Write( mode, modeBits );
				uint rest = bits.Read( 8 - modeBits );
				isLong = mode < modes && longBlock[mode];
				if ( isLong )
				{
					bool nextLong = false;
					if ( next + 2 <= end && U16( file, next ) > 0 && next + 2 < end )
					{
						uint following = new BitReader( file.Slice( next + 2, 1 ) ).Read( modeBits );
						nextLong = following < modes && longBlock[following];
					}
					packet.Write( previousLong ? 1u : 0, 1 );
					packet.Write( nextLong ? 1u : 0, 1 );
				}
				packet.Write( rest, 8 - modeBits );
				for ( int i = 1; i < size; i++ ) packet.Write( file[body + i], 8 );
			}
			else
			{
				uint mode = new BitReader( file.Slice( body, 1 ) ).Read( 1 + modeBits ) >> 1;
				isLong = mode < modes && longBlock[mode];
				for ( int i = 0; i < size; i++ ) packet.Write( file[body + i], 8 );
			}
			previousLong = isLong;

			// Each packet after the first finishes a quarter of its own block and of the one before.
			int block = isLong ? large : small;
			if ( before != 0 ) position += (before + block) / 4;
			before = block;
			bool last = next + 2 > end;
			pages.Packet( packet.ToArray(), last && samples > 0 ? Math.Min( position, samples ) : position );
			at = next;
		}
		return pages.Finish();
	}

	static void Header( BitWriter to, uint type )
	{
		to.Write( type, 8 );
		foreach ( byte letter in "vorbis"u8 ) to.Write( letter, 8 );
	}

	static uint Copy( ref BitReader from, BitWriter to, int bits )
	{
		uint value = from.Read( bits );
		to.Write( value, bits );
		return value;
	}

	/// <summary>
	/// How many bits it takes to write a number.
	/// </summary>
	static int Log( uint value )
	{
		int bits = 0;
		for ( ; value != 0; value >>= 1 ) bits++;
		return bits;
	}

	/// <summary>
	/// Writes out in full one codebook of the library, which keeps each packed small.
	/// </summary>
	static void Codebook( byte[] library, int index, BitWriter to )
	{
		int table = (int)U32( library, library.Length - 4 );
		int count = (library.Length - table) / 4;
		if ( index < 0 || index >= count - 1 ) throw new InvalidDataException( $"Vorbis codebook {index} is not in the library." );
		int start = (int)U32( library, table + index * 4 ), finish = (int)U32( library, table + index * 4 + 4 );
		var from = new BitReader( library.AsSpan( start, finish - start ) );

		uint dimensions = from.Read( 4 ), entries = from.Read( 14 );
		to.Write( 0x564342, 24 );
		to.Write( dimensions, 16 );
		to.Write( entries, 24 );
		if ( Copy( ref from, to, 1 ) != 0 )
		{
			Copy( ref from, to, 5 );
			for ( uint entry = 0; entry < entries; ) entry += Copy( ref from, to, Log( entries - entry ) );
		}
		else
		{
			int lengthBits = (int)from.Read( 3 );
			bool sparse = from.Read( 1 ) != 0;
			if ( lengthBits is 0 or > 5 ) throw new InvalidDataException( "Vorbis codebook has a bad length size." );
			to.Write( sparse ? 1u : 0, 1 );
			for ( int i = 0; i < entries; i++ )
			{
				if ( sparse && Copy( ref from, to, 1 ) == 0 ) continue;
				to.Write( from.Read( lengthBits ), 5 );
			}
		}

		uint lookup = from.Read( 1 );
		to.Write( lookup, 4 );
		if ( lookup != 1 ) return;
		Copy( ref from, to, 32 );
		Copy( ref from, to, 32 );
		int valueBits = (int)Copy( ref from, to, 4 ) + 1;
		Copy( ref from, to, 1 );
		uint values = LookupValues( entries, dimensions );
		for ( int i = 0; i < values; i++ ) Copy( ref from, to, valueBits );
	}

	/// <summary>
	/// How many values a codebook's lattice has to a side: the most whose power, by the book's dimensions, fits its entries.
	/// </summary>
	static uint LookupValues( uint entries, uint dimensions )
	{
		int bits = Log( entries );
		uint values = entries >> (int)((bits - 1) * (dimensions - 1) / dimensions);
		while ( true )
		{
			ulong low = 1, high = 1;
			for ( int i = 0; i < dimensions; i++ )
			{
				low *= values;
				high *= values + 1;
			}
			if ( low <= entries && high > entries ) return values;
			if ( low > entries ) values--;
			else values++;
		}
	}

	static ushort U16( ReadOnlySpan<byte> data, int at ) => (ushort)(data[at] | data[at + 1] << 8);

	static uint U32( ReadOnlySpan<byte> data, int at ) => (uint)(data[at] | data[at + 1] << 8 | data[at + 2] << 16 | data[at + 3] << 24);

	/// <summary>
	/// Reads numbers of any width from bytes, lowest bit first, as Vorbis packs them.
	/// </summary>
	ref struct BitReader( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> data = data;
		int at;

		public uint Read( int bits )
		{
			uint value = 0;
			for ( int i = 0; i < bits; i++, at++ )
			{
				if ( at >> 3 >= data.Length ) throw new InvalidDataException( "Vorbis data ends early." );
				if ( (data[at >> 3] & (1 << (at & 7))) != 0 ) value |= 1u << i;
			}
			return value;
		}
	}

	sealed class BitWriter
	{
		readonly List<byte> bytes = [];
		int filled;

		public void Write( uint value, int bits )
		{
			for ( int i = 0; i < bits; i++ )
			{
				if ( filled == 0 ) bytes.Add( 0 );
				if ( (value & (1u << i)) != 0 ) bytes[^1] |= (byte)(1 << filled);
				filled = (filled + 1) & 7;
			}
		}

		public byte[] ToArray() => bytes.ToArray();
	}

	/// <summary>
	/// Lays packets out in Ogg pages.
	/// </summary>
	sealed class OggWriter( uint serial )
	{
		static readonly uint[] Checks = MakeChecks();
		readonly MemoryStream file = new();
		readonly List<byte> lacing = [];
		readonly List<byte> body = [];
		long position = -1, ended;
		uint sequence;
		bool continued, started;

		/// <summary>
		/// Adds a packet, with the count of samples the stream has played once it ends.
		/// </summary>
		public void Packet( byte[] packet, long granule )
		{
			int at = 0;
			while ( true )
			{
				int part = Math.Min( packet.Length - at, 255 );
				lacing.Add( (byte)part );
				for ( int i = 0; i < part; i++ ) body.Add( packet[at + i] );
				at += part;
				bool done = part < 255;
				if ( done ) position = ended = granule;
				if ( lacing.Count == 255 )
				{
					Page( false );
					continued = !done;
				}
				if ( done ) break;
			}
		}

		public void Flush()
		{
			if ( lacing.Count > 0 ) Page( false );
		}

		public byte[] Finish()
		{
			Page( true );
			return file.ToArray();
		}

		void Page( bool last )
		{
			// A page tells the time of the last packet to end on it, or that none does.
			long granule = last ? ended : position;
			position = -1;
			var page = new byte[27 + lacing.Count + body.Count];
			"OggS"u8.CopyTo( page );
			page[5] = (byte)((continued ? 1 : 0) | (started ? 0 : 2) | (last ? 4 : 0));
			for ( int i = 0; i < 8; i++ ) page[6 + i] = (byte)(granule >> (i * 8));
			for ( int i = 0; i < 4; i++ ) page[14 + i] = (byte)(serial >> (i * 8));
			for ( int i = 0; i < 4; i++ ) page[18 + i] = (byte)(sequence >> (i * 8));
			page[26] = (byte)lacing.Count;
			lacing.CopyTo( page, 27 );
			body.CopyTo( page, 27 + lacing.Count );

			uint check = 0;
			foreach ( byte value in page ) check = (check << 8) ^ Checks[(check >> 24) ^ value];
			for ( int i = 0; i < 4; i++ ) page[22 + i] = (byte)(check >> (i * 8));
			file.Write( page );
			lacing.Clear();
			body.Clear();
			sequence++;
			started = true;
			continued = false;
		}

		static uint[] MakeChecks()
		{
			var table = new uint[256];
			for ( uint i = 0; i < 256; i++ )
			{
				uint value = i << 24;
				for ( int bit = 0; bit < 8; bit++ ) value = (value & 0x80000000) != 0 ? (value << 1) ^ 0x04C11DB7 : value << 1;
				table[i] = value;
			}
			return table;
		}
	}
}
