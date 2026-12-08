using System;

namespace Doom.Wad;

partial class MapData
{
	private static Thing ParseHexenThing( ReadOnlySpan<byte> record )
	{
		var options = U16( record, 12 );
		var flags = (ThingFlags)(options & 15);
		if ( (options & 0x100) == 0 ) flags |= ThingFlags.MultiplayerOnly;
		return new( I16( record, 2 ), I16( record, 4 ), I16( record, 8 ), U16( record, 10 ), flags, I16( record, 6 ) );
	}

	private static Linedef ParseHexenLine( ReadOnlySpan<byte> record )
	{
		var flags = U16( record, 4 );
		int activation = (flags >> 10) & 7;
		// Translate supported actions before the classic special dispatcher sees them.
		ushort special = (record[6], activation) switch
		{
			(243, 0) => 52, (243, 1) => 11,
			(244, 0) => 124, (244, 1) => 51,
			_ => 0
		};
		return new( U16( record, 0 ), U16( record, 2 ), (LinedefFlags)(flags & 0x1ff), special, 0, U16( record, 12 ), U16( record, 14 ) );
	}

	// Hexen sector actions have a different numbering scheme from Doom's.
	private static Sector ParseHexenSector( ReadOnlySpan<byte> record ) => ParseSector( record ) with { Special = 0 };
}
