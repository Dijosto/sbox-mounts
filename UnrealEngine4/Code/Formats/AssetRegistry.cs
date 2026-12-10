using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// The cooked asset registry: every asset in the game with its class and the tags its class
/// publishes, so the content can be listed without opening a package.
/// </summary>
internal static class AssetRegistry
{
	internal sealed record Asset( string Package, string Name, string Class, Dictionary<string, string> Tags );

	public static List<Asset> Read( byte[] data )
	{
		var names = new NameTable();
		var reader = new UnrealReader( data );
		reader.Skip( 16 + 4 ); // Version GUID and number
		long nameOffset = reader.ReadInt64();
		int start = reader.Position;
		reader.Position = (int)nameOffset;
		names.Names = new string[reader.ReadInt32()];
		for ( int i = 0; i < names.Names.Length; i++ )
		{
			names.Names[i] = reader.ReadString();
			reader.Skip( 4 ); // Hashes
		}

		reader.Position = start;
		int count = reader.ReadInt32();
		var assets = new List<Asset>( count );
		for ( int i = 0; i < count; i++ )
		{
			names.Read( reader ); // Object path
			names.Read( reader ); // Package path
			var type = names.Read( reader );
			var package = names.Read( reader );
			var name = names.Read( reader );
			int tagCount = reader.ReadInt32();
			var tags = new Dictionary<string, string>( tagCount );
			for ( int t = 0; t < tagCount; t++ )
			{
				var key = names.Read( reader );
				tags[key] = reader.ReadString();
			}
			reader.Skip( reader.ReadInt32() * 4 + 4 ); // Chunks, package flags
			assets.Add( new Asset( package, name, type, tags ) );
		}
		return assets;
	}

	sealed class NameTable
	{
		public string[] Names;

		public string Read( UnrealReader reader )
		{
			int index = reader.ReadInt32();
			int number = reader.ReadInt32();
			return number == 0 ? Names[index] : $"{Names[index]}_{number - 1}";
		}
	}
}
