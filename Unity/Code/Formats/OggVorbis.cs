using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Unity.Formats;

/// <summary>
/// Writes an Ogg Vorbis file from the bare Vorbis packets FMOD keeps: the three headers FMOD leaves out,
/// then the packets in pages stamped with the sample each ends on.
/// </summary>
internal static class OggVorbis
{
	public static byte[] Write( FmodSample sample )
	{
		if ( !VorbisSetups.TryGet( sample.VorbisSetup, out var setup ) )
			throw new NotSupportedException( $"Unknown Vorbis setup {sample.VorbisSetup:X8}." );

		var pages = new PageWriter();

		Span<byte> identification = stackalloc byte[30];
		identification.Clear();
		identification[0] = 1;
		"vorbis"u8.CopyTo( identification[1..] );
		identification[11] = (byte)sample.Channels;
		BinaryPrimitives.WriteInt32LittleEndian( identification[12..], sample.Frequency );
		identification[28] = (byte)(Log2( setup.ShortBlock ) | (Log2( setup.LongBlock ) << 4));
		identification[29] = 1;
		pages.Write( identification, 0, flush: true );

		var vendor = "s&box"u8;
		Span<byte> comment = stackalloc byte[7 + 4 + vendor.Length + 4 + 1];
		comment.Clear();
		comment[0] = 3;
		"vorbis"u8.CopyTo( comment[1..] );
		BinaryPrimitives.WriteInt32LittleEndian( comment[7..], vendor.Length );
		vendor.CopyTo( comment[11..] );
		comment[^1] = 1;
		pages.Write( comment, 0 );
		pages.Write( setup.Header, 0, flush: true );

		// A packet's first bit says it is audio, the next ones which mode it uses, and so whether its block is long.
		int modeBits = 0;
		while ( (1 << modeBits) < setup.LongModes.Length ) modeBits++;

		var data = sample.Data.AsSpan();
		long position = 0;
		int offset = 0, previous = 0, packets = 0;
		while ( offset + 2 <= data.Length )
		{
			int size = BinaryPrimitives.ReadUInt16LittleEndian( data[offset..] );
			offset += 2;
			if ( size == 0 || offset + size > data.Length ) break;
			var packet = data.Slice( offset, size );
			offset += size;

			int mode = (packet[0] >> 1) & ((1 << modeBits) - 1);
			int block = mode < setup.LongModes.Length && setup.LongModes[mode] ? setup.LongBlock : setup.ShortBlock;
			// Each block overlaps the one before it, and the first only primes the overlap.
			if ( previous != 0 ) position += (previous + block) / 4;
			previous = block;

			bool last = offset + 2 > data.Length || BinaryPrimitives.ReadUInt16LittleEndian( data[offset..] ) == 0;
			// The last page's position cuts the padding off the end of the sound.
			if ( last && sample.SampleCount > 0 ) position = Math.Min( position, sample.SampleCount );
			// The first page's position tells a decoder where the sound starts, so it must not also be the page
			// that cuts the end off: it closes as soon as it has a position.
			pages.Write( packet, position, last, flush: ++packets == 2 );
		}
		return pages.Finish();
	}

	static int Log2( int value )
	{
		int bits = 0;
		while ( (1 << bits) < value ) bits++;
		return bits;
	}

	sealed class PageWriter
	{
		readonly MemoryStream output = new();
		readonly MemoryStream body = new();
		readonly List<byte> lacing = [];
		long granule = -1;
		int sequence;
		bool continued, ended;

		public void Write( ReadOnlySpan<byte> packet, long position, bool last = false, bool flush = false )
		{
			// A packet is cut into segments of 255 bytes, and ends with a shorter one.
			int offset = 0;
			while ( true )
			{
				if ( lacing.Count == 255 ) Flush( false, offset > 0 );
				int segment = Math.Min( packet.Length - offset, 255 );
				lacing.Add( (byte)segment );
				body.Write( packet.Slice( offset, segment ) );
				offset += segment;
				if ( segment < 255 ) break;
			}
			granule = position;
			if ( last || flush || body.Length >= 4096 ) Flush( last, false );
		}

		void Flush( bool last, bool midPacket )
		{
			if ( lacing.Count == 0 ) return;
			Span<byte> header = stackalloc byte[27];
			header.Clear();
			"OggS"u8.CopyTo( header );
			header[5] = (byte)((continued ? 1 : 0) | (sequence == 0 ? 2 : 0) | (last ? 4 : 0));
			BinaryPrimitives.WriteInt64LittleEndian( header[6..], granule );
			BinaryPrimitives.WriteInt32LittleEndian( header[14..], 1 );
			BinaryPrimitives.WriteInt32LittleEndian( header[18..], sequence++ );
			header[26] = (byte)lacing.Count;

			var segments = lacing.ToArray();
			var content = body.GetBuffer().AsSpan( 0, (int)body.Length );
			uint checksum = Checksum( Checksum( Checksum( 0, header ), segments ), content );
			BinaryPrimitives.WriteUInt32LittleEndian( header[22..], checksum );
			output.Write( header );
			output.Write( segments );
			output.Write( content );

			lacing.Clear();
			body.SetLength( 0 );
			// A page that no packet ends on has no position.
			granule = -1;
			continued = midPacket;
			ended |= last;
		}

		public byte[] Finish()
		{
			Flush( !ended, false );
			return output.ToArray();
		}

		static readonly uint[] table = BuildTable();

		static uint[] BuildTable()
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

		static uint Checksum( uint checksum, ReadOnlySpan<byte> data )
		{
			foreach ( byte value in data ) checksum = (checksum << 8) ^ table[(checksum >> 24) ^ value];
			return checksum;
		}
	}
}
