using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

internal readonly record struct WorldObject( int Model, Vec3 Right, Vec3 Up, Vec3 Forward, Vec3 Position );

internal sealed partial record RvWorld
{
	public string[] Models { get; private set; } = [];
	public WorldObject[] Objects { get; private set; } = [];

	public string[] Materials { get; private set; } = [];

	void ReadPlacements( BinaryReader reader, int layers, bool dayz )
	{
		int materials = reader.Count();
		Materials = new string[materials];
		for ( int i = 0; i < materials; i++ )
		{
			Materials[i] = RvUtility.ForwardSlashes( reader.CString() ).ToLowerInvariant();
			reader.ReadByte();
		}
		Models = new string[reader.Count( 65536 )];
		for ( int i = 0; i < Models.Length; i++ )
			Models[i] = RvUtility.ForwardSlashes( reader.CString() ).ToLowerInvariant();

		int entities = reader.Count();
		for ( int i = 0; i < entities; i++ )
		{
			reader.CString();
			reader.CString();
			reader.Skip( dayz ? 20 : 16 ); // Position and object ID, then flags in DayZ
		}
		SkipGrid( reader );
		int objectBytes = reader.ReadInt32();
		SkipGrid( reader );
		reader.ReadUInt32(); // Map info size
		reader.Block( layers * layers );
		reader.Block( Resolution * Resolution );
		reader.ReadUInt32(); // Highest object ID
		reader.Skip( reader.ReadUInt32() ); // Road network
		int objectSize = dayz ? 64 : 60;
		if ( objectBytes < 0 || objectBytes % objectSize != 0 || objectBytes > reader.BaseStream.Length - reader.BaseStream.Position )
			throw new InvalidDataException( "Invalid OPRW object table." );
		Objects = new WorldObject[objectBytes / objectSize];
		for ( int i = 0; i < Objects.Length; i++ )
		{
			reader.ReadUInt32(); // Object ID
			int model = reader.Count( Models.Length - 1 );
			Objects[i] = new( model, reader.Triple(), reader.Triple(), reader.Triple(), reader.Triple() );
			reader.Skip( objectSize - 56 ); // Shape flags
		}
	}
}
