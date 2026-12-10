using System;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// What a game's Wwise sound banks hold between them: the sounds each named event plays, and where each
/// sound's data is kept. A bank's objects point at each other by ids that hold across all the banks.
/// </summary>
sealed class WwiseBanks
{
	/// <summary>
	/// A sound's data: a file of its own, or a stretch of a bank.
	/// </summary>
	public readonly record struct Media( string File, long Offset, int Size );

	/// <summary>
	/// One sound an event may play.
	/// </summary>
	public readonly record struct Sound( uint Source, bool Loop, bool Layer = false );

	readonly UnrealContent content;
	readonly Dictionary<uint, Media> embedded = [];
	readonly Dictionary<uint, List<uint>> events = [];
	readonly Dictionary<uint, (int Type, uint Target)> actions = [];
	readonly Dictionary<uint, uint> parents = [];
	readonly Dictionary<uint, Sound> sounds = [];
	readonly Dictionary<uint, int> types = [];
	readonly List<string> folders = [];
	readonly Dictionary<uint, (float Least, float Most)> repeats = [];
	readonly Dictionary<uint, int> home = [];
	readonly List<List<uint>> housed = [];
	Dictionary<uint, List<uint>> children;

	public WwiseBanks( UnrealContent content ) => this.content = content;

	/// <summary>
	/// Reads a bank's index and objects, leaving the sound data it carries unread.
	/// </summary>
	public void Add( string file )
	{
		long size = content.FileSize( file );
		string folder = file[..(file.LastIndexOf( '/' ) + 1)];
		if ( !folders.Contains( folder ) ) folders.Add( folder );
		byte[] index = null;
		housed.Add( [] );
		for ( long at = 0; at + 8 <= size; )
		{
			var header = content.ReadFile( file, at, 8 );
			int length = BitConverter.ToInt32( header, 4 );
			string tag = System.Text.Encoding.ASCII.GetString( header, 0, 4 );
			if ( length < 0 ) return;
			if ( tag == "DIDX" ) index = content.ReadFile( file, at + 8, length );
			if ( tag == "DATA" && index is not null )
			{
				for ( int i = 0; i + 12 <= index.Length; i += 12 )
					embedded.TryAdd( BitConverter.ToUInt32( index, i ), new Media( file, at + 8 + BitConverter.ToUInt32( index, i + 4 ), BitConverter.ToInt32( index, i + 8 ) ) );
			}
			if ( tag == "HIRC" ) ReadObjects( content.ReadFile( file, at + 8, length ) );
			at += 8 + length;
		}
	}

	void ReadObjects( byte[] data )
	{
		int count = BitConverter.ToInt32( data, 0 );
		for ( int at = 4, i = 0; i < count && at + 9 <= data.Length; i++ )
		{
			int type = data[at], length = BitConverter.ToInt32( data, at + 1 ), body = at + 5;
			at = body + length;
			if ( length < 4 || at > data.Length ) break;
			uint id = BitConverter.ToUInt32( data, body );
			types.TryAdd( id, type );
			switch ( type )
			{
				case 2 when length >= 28:
					{
						// A sound: its source, then what every node carries, its parent among it.
						int node = Node( data, body + 18, at );
						if ( node < 0 ) break;
						parents.TryAdd( id, BitConverter.ToUInt32( data, node ) );
						sounds.TryAdd( id, new Sound( BitConverter.ToUInt32( data, body + 9 ), Loops( data, node + 4, at ) ) );
						break;
					}
				case 3 when length >= 10:
					actions.TryAdd( id, (BitConverter.ToUInt16( data, body + 4 ), BitConverter.ToUInt32( data, body + 6 )) );
					break;
				case 4 when length >= 5:
					{
						var list = new List<uint>();
						for ( int k = 0; k < data[body + 4] && body + 9 + k * 4 <= at; k++ ) list.Add( BitConverter.ToUInt32( data, body + 5 + k * 4 ) );
						if ( events.TryAdd( id, list ) )
						{
							home[id] = housed.Count - 1;
							housed[^1].Add( id );
						}
						break;
					}
				case 5 or 6 or 7 or 9:
					{
						// Containers that pick among their children, and folders of them.
						int node = Node( data, body + 4, at );
						if ( node >= 0 ) parents.TryAdd( id, BitConverter.ToUInt32( data, node ) );
						if ( type == 5 && Repeat( data, body, at ) is { } repeat ) repeats.TryAdd( id, repeat );
						break;
					}
				case 10 or 12 or 13:
					{
						// Music: segments, and the containers that pick among them. One flag byte comes first.
						int node = Node( data, body + 5, at );
						if ( node >= 0 ) parents.TryAdd( id, BitConverter.ToUInt32( data, node ) );
						break;
					}
				case 11 when length >= 27:
					{
						// A music track: its sources, when each plays, how each is faded, and then what every node carries.
						int sources = BitConverter.ToInt32( data, body + 5 );
						if ( sources is < 1 or > 256 ) break;
						int next = body + 9 + sources * 14;
						if ( sources < 1 || next + 4 > at ) break;
						int items = BitConverter.ToInt32( data, next );
						if ( items is < 0 or > 4096 ) break;
						next += 4 + items * 40 + (items > 0 ? 4 : 0);
						if ( next + 4 > at ) break;
						int fades = BitConverter.ToInt32( data, next );
						next += 4;
						for ( int k = 0; k < fades && next > 0 && next + 12 <= at; k++ )
						{
							int points = BitConverter.ToInt32( data, next + 8 );
							next = points is < 0 or > 4096 ? at : next + 12 + points * 12;
						}
						int node = Node( data, next, at );
						if ( node < 0 ) break;
						parents.TryAdd( id, BitConverter.ToUInt32( data, node ) );
						sounds.TryAdd( id, new Sound( BitConverter.ToUInt32( data, body + 14 ), true, Steered( data, node + 4, at ) ) );
						break;
					}
			}
		}
	}

	/// <summary>
	/// Where a node's parent id sits, given where what every node carries begins: past its effects and its bus.
	/// </summary>
	static int Node( byte[] data, int at, int end )
	{
		if ( at + 2 > end ) return -1;
		int effects = data[at + 1];
		at += 2;
		if ( effects > 0 ) at += 1 + effects * 7;
		at += 1 + 4;
		return at + 4 <= end ? at : -1;
	}

	/// <summary>
	/// How long a container that picks at random waits between one pick and the next, in seconds, if it goes on
	/// picking for ever: a bird that sings every so often. A container ends with the list of what it picks among
	/// and, before that, its children; its own settings come just before those.
	/// </summary>
	static (float, float)? Repeat( byte[] data, int from, int end )
	{
		for ( int picks = 0; picks < 256; picks++ )
		{
			int list = end - 2 - picks * 8, children = list - 4 - picks * 4, settings = children - 24;
			if ( settings < from ) break;
			if ( BitConverter.ToUInt16( data, list ) != picks || BitConverter.ToInt32( data, children ) != picks ) continue;
			bool forever = BitConverter.ToUInt16( data, settings ) == 0, continuous = (data[settings + 23] & 0x08) != 0;
			if ( !forever || !continuous ) return null;
			float wait = BitConverter.ToSingle( data, settings + 6 ) / 1000f;
			return (MathF.Max( wait + BitConverter.ToSingle( data, settings + 10 ) / 1000f, 0.1f ), MathF.Max( wait + BitConverter.ToSingle( data, settings + 14 ) / 1000f, 0.1f ));
		}
		return null;
	}

	/// <summary>
	/// Whether a node is set to repeat for ever: among the properties after its parent, the loop count, at none.
	/// </summary>
	static bool Loops( byte[] data, int at, int end )
	{
		at++;
		if ( at >= end ) return false;
		int count = data[at++];
		for ( int i = 0; i < count && at + count + i * 4 + 4 <= end; i++ )
			if ( data[at + i] == 0x3A ) return BitConverter.ToInt32( data, at + count + i * 4 ) == 0;
		return false;
	}

	/// <summary>
	/// Whether something in the game steers a node as it plays, by a state or a parameter: a layer of music
	/// brought in and out over the one that always plays. Read from what follows a node's parent.
	/// </summary>
	static bool Steered( byte[] data, int at, int end )
	{
		try
		{
			at++;
			at += 1 + data[at] * 5;
			at += 1 + data[at] * 9;
			// Placed in space: more follows than a track of music has cause for.
			if ( (data[at++] & 0x02) != 0 ) return true;
			at += (data[at] & 0x08) != 0 ? 17 : 1;
			at += 6;
			at += 1 + data[at] * 3;
			int groups = data[at++];
			if ( groups > 0 ) return true;
			return at + 2 > end || BitConverter.ToUInt16( data, at ) > 0;
		}
		catch ( IndexOutOfRangeException )
		{
			return true;
		}
	}

	/// <summary>
	/// Ties the objects together once every bank is read.
	/// </summary>
	public void Finish()
	{
		children = [];
		foreach ( var (child, parent) in parents )
		{
			if ( !children.TryGetValue( parent, out var list ) ) children[parent] = list = [];
			list.Add( child );
		}
	}

	/// <summary>
	/// The id Wwise knows a name by: a hash of its letters in lower case.
	/// </summary>
	public static uint Hash( string name )
	{
		uint hash = 2166136261;
		foreach ( char letter in name.ToLowerInvariant() ) hash = (hash * 16777619) ^ (byte)letter;
		return hash;
	}

	/// <summary>
	/// The sounds an event plays: what its play actions start, and everything under that.
	/// </summary>
	public List<Sound> Sounds( string name ) => Sounds( name, out _ );

	/// <summary>
	/// The sounds an event plays, and how long it waits between them if it goes on playing one after another.
	/// </summary>
	public List<Sound> Sounds( string name, out (float Least, float Most)? repeat )
	{
		repeat = null;
		var found = new List<Sound>();
		uint id = Hash( name );
		if ( !events.TryGetValue( id, out var list ) ) return found;

		// Music is one event that plays whatever the level's state picks, and an event to a level that sets the state:
		// an event that starts nothing itself and sets a state stands for what its own bank's events play.
		bool plays = list.Exists( a => actions.TryGetValue( a, out var act ) && act.Type >> 8 == 4 );
		if ( !plays && list.Exists( a => actions.TryGetValue( a, out var act ) && act.Type >> 8 == 0x12 ) )
		{
			list = [];
			foreach ( uint other in housed[home[id]] ) list.AddRange( events[other] );
		}

		var seen = new HashSet<uint>();
		foreach ( uint action in list )
		{
			if ( !actions.TryGetValue( action, out var act ) || act.Type >> 8 != 4 ) continue;
			var open = new Stack<uint>();
			open.Push( act.Target );
			while ( open.Count > 0 )
			{
				uint node = open.Pop();
				if ( !seen.Add( node ) ) continue;
				if ( repeat is null && repeats.TryGetValue( node, out var wait ) ) repeat = wait;
				if ( sounds.TryGetValue( node, out var sound ) && Find( sound.Source ) is not null && !found.Exists( f => f.Source == sound.Source && f.Layer == sound.Layer ) ) found.Add( sound );
				if ( children.TryGetValue( node, out var under ) )
					foreach ( uint child in under ) open.Push( child );
			}
		}
		// Music is the tracks that always play: the layers steered in and out over them are not heard alone.
		if ( found.Exists( f => !f.Layer ) ) found.RemoveAll( f => f.Layer );
		return found;
	}

	/// <summary>
	/// Where a source's data is: a file of its own when it has one, since a bank may carry only the start of
	/// a sound that streams, or else the stretch of the bank that holds it.
	/// </summary>
	public Media? Find( uint source )
	{
		foreach ( string folder in folders )
		{
			string loose = $"{folder}{source}.wem";
			long size = content.FileSize( loose );
			if ( size > 0 ) return new Media( loose, 0, (int)size );
		}
		return embedded.TryGetValue( source, out var media ) ? media : null;
	}

	public byte[] Read( Media media ) => content.ReadFile( media.File, media.Offset, media.Size );
}
