namespace RealVirtuality;

internal sealed partial record RvWorld
{
	// A ushort leaf repeats two horizontally adjacent samples. Branches subdivide 4 x 4.
	static ushort[] ReadMaterialGrid( BinaryReader reader, int size )
	{
		var grid = new ushort[size * size];
		int extent = 1;
		while ( extent < size )
			extent *= 4;
		void Leaf( int x, int y, int width, int height )
		{
			ushort even = reader.ReadUInt16(), odd = reader.ReadUInt16();
			for ( int row = y; row < Math.Min( size, y + height ); row++ )
				for ( int col = x; col < Math.Min( size, x + width ); col++ )
					grid[row * size + col] = (col & 1) == 0 ? even : odd;
		}
		void Node( int x, int y, int width, int height )
		{
			if ( height < 4 )
				throw new InvalidDataException( "Invalid material grid subdivision." );
			int branches = reader.ReadUInt16();
			width /= 4;
			height /= 4;
			for ( int i = 0; i < 16; i++ )
			{
				int col = x + (i % 4) * width, row = y + (i / 4) * height;
				if ( (branches & (1 << i)) == 0 )
					Leaf( col, row, width, height );
				else
					Node( col, row, width, height );
			}
		}
		if ( reader.ReadBoolean() )
			Node( 0, 0, 2 * extent, extent );
		else
			Leaf( 0, 0, size, size );
		return grid;
	}
}
