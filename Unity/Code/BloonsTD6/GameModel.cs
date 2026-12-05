using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Formats;

namespace Unity.BloonsTD6;

/// <summary>
/// The game's own numbers: what each bloon and monkey is, and the bloons each round sends.
/// The rounds are an asset. The rest is the model the game simulates, which it keeps in one file of its own
/// format: every object in it, numbered, one kind after another.
/// </summary>
internal sealed class GameModel
{
	/// <summary>
	/// Speed is in the game's units a second. A hit is shrugged off if it shares a bit with <see cref="Immune"/>.
	/// </summary>
	public sealed record Bloon( string Id, string BaseId, float Speed, float Health, int Immune, string[] Tags, string[] Children )
	{
		public bool Has( string tag ) => Array.IndexOf( Tags, tag ) >= 0;
	}

	/// <summary>
	/// What a projectile does to what it touches. <see cref="CantPop"/> is the bloon immunities that stop it.
	/// </summary>
	public sealed record Hit( float Damage, float Pierce, float Radius, int CantPop );

	/// <summary>
	/// A monkey's attack: so many projectiles, spread over an angle, each flying at a speed for a time.
	/// A projectile that does no damage of its own goes off in a <see cref="Blast"/>.
	/// </summary>
	public sealed record Tower( string Id, float Range, float Interval, int Count, float Spread, float Speed, float Lifespan, Hit Hit, Hit Blast );

	/// <summary>
	/// Bloons of one kind sent evenly over a time, in seconds from the start of the round.
	/// </summary>
	public readonly record struct Group( string Bloon, int Count, float Start, float Duration );

	public Dictionary<string, Bloon> Bloons { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Tower> Towers { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<Group[]> Rounds { get; } = [];

	/// <summary>
	/// The bloon immunities, as the model numbers them.
	/// </summary>
	public const int Lead = 1, Black = 2, White = 4, Purple = 8, Frozen = 16;

	/// <summary>
	/// Reads what it can. A part whose layout isn't the one known is left out, and what went wrong with it
	/// is added to <paramref name="problems"/>.
	/// </summary>
	public static GameModel Read( byte[] model, UnityStruct roundSet, IEnumerable<string> towers, List<string> problems )
	{
		var game = new GameModel();
		if ( roundSet is not null )
		{
			foreach ( UnityStruct round in roundSet.Array( "rounds" ) )
			{
				var groups = new List<Group>();
				foreach ( UnityStruct group in round.Array( "bloonGroups" ) )
					groups.Add( new( group.String( "bloon" ), group.Int( "count" ), group.Float( "start" ), group.Float( "duration" ) ) );
				game.Rounds.Add( [.. groups] );
			}
		}
		if ( model is null ) return game;

		var reader = new Reader( model );
		try
		{
			reader.ReadPools();
			foreach ( var bloon in reader.ReadBloons() ) game.Bloons[bloon.Id] = bloon;
		}
		catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
		{
			problems.Add( $"bloons: {e.Message}" );
		}
		foreach ( var id in towers )
		{
			try
			{
				game.Towers[id] = reader.ReadTower( id );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
			{
				problems.Add( $"{id}: {e.Message}" );
			}
		}
		return game;
	}

	/// <summary>
	/// Objects of one class, numbered from <see cref="First"/>. Each has a name, then the fields of each class
	/// it derives from are kept together, for all the objects in turn, from <see cref="Body"/> on.
	/// </summary>
	sealed record Section( int First, int Count, string[] Names, int Body )
	{
		public int End;
		public bool Holds( int id ) => id >= First && id < First + Count;

		/// <summary>
		/// The class the objects are of, which their names start with.
		/// </summary>
		public string Class
		{
			get
			{
				if ( Names is null ) return null;
				foreach ( var name in Names )
				{
					if ( string.IsNullOrEmpty( name ) ) continue;
					int end = name.IndexOf( '_' );
					return end < 0 ? name : name[..end];
				}
				return null;
			}
		}
	}

	sealed class Reader( byte[] data )
	{
		// Arrays come first, numbered from one: for arrays of numbers and text what they hold, for arrays of
		// objects only how long each is. What those hold comes at the end of the file, once every object is made.
		readonly List<(int First, int[] Lengths)> objectArrays = [];
		readonly Dictionary<int, int[][]> arrayContents = [];
		string[][] strings;
		int firstString;

		readonly List<Section> sections = [];
		bool walked;

		int Total => I32( 0 );
		int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );
		float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( at ) );

		/// <summary>
		/// Text is its length, seven bits to a byte, then the bytes. Where a field can be empty a byte before
		/// it says whether it is.
		/// </summary>
		string Text( ref int at, bool canBeNull )
		{
			if ( canBeNull )
			{
				byte missing = data[at++];
				if ( missing == 1 ) return null;
				if ( missing != 0 ) throw new InvalidDataException( "Text isn't where it was expected." );
			}
			int length = 0, shift = 0;
			while ( true )
			{
				byte part = data[at++];
				length |= (part & 0x7F) << shift;
				shift += 7;
				if ( part < 0x80 ) break;
				if ( shift > 21 ) throw new InvalidDataException( "Text isn't where it was expected." );
			}
			if ( length > data.Length - at ) throw new InvalidDataException( "Text runs past the end." );
			var text = Encoding.UTF8.GetString( data, at, length );
			at += length;
			return text;
		}

		public void ReadPools()
		{
			int at = 4, id = 1;
			Lengths( ref at, ref id );
			Numbers( ref at, ref id );
			Numbers( ref at, ref id );
			Lengths( ref at, ref id );
			Lengths( ref at, ref id );

			int count = I32( at );
			at += 4;
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The text arrays aren't where they were expected." );
			firstString = id;
			strings = new string[count][];
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				if ( length < 0 || length > 4096 ) throw new InvalidDataException( "The text arrays aren't where they were expected." );
				strings[i] = new string[length];
				for ( int j = 0; j < length; j++ ) strings[i][j] = Text( ref at, true );
			}
			id += count;

			// Arrays of a name and a flag.
			count = I32( at );
			at += 4;
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				at += 4;
				for ( int j = 0; j < length; j++ )
				{
					Text( ref at, false );
					at++;
				}
			}
			id += count;

			// The behaviours of towers and projectiles, then the weapons of attacks.
			Lengths( ref at, ref id );
			Lengths( ref at, ref id );
		}

		void Lengths( ref int at, ref int id )
		{
			int count = I32( at );
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The arrays aren't where they were expected." );
			var lengths = new int[count];
			for ( int i = 0; i < count; i++ ) lengths[i] = I32( at + 4 + i * 4 );
			objectArrays.Add( (id, lengths) );
			at += 4 + count * 4;
			id += count;
		}

		void Numbers( ref int at, ref int id )
		{
			int count = I32( at );
			if ( count < 0 || count > Total ) throw new InvalidDataException( "The arrays aren't where they were expected." );
			at += 4;
			for ( int i = 0; i < count; i++ )
			{
				int length = I32( at );
				if ( length < 0 || length > data.Length / 4 ) throw new InvalidDataException( "The arrays aren't where they were expected." );
				at += 4 + length * 4;
			}
			id += count;
		}

		string[] Strings( int id ) => id >= firstString && id < firstString + strings.Length ? strings[id - firstString] : null;

		/// <summary>
		/// The objects an array holds.
		/// </summary>
		int[] Objects( int id )
		{
			foreach ( var (first, lengths) in objectArrays )
			{
				if ( id < first || id >= first + lengths.Length ) continue;
				if ( !arrayContents.TryGetValue( first, out var contents ) )
				{
					// Each array's number, then what it holds, after how many arrays there are.
					Span<byte> start = stackalloc byte[8];
					BinaryPrimitives.WriteInt32LittleEndian( start, lengths.Length );
					BinaryPrimitives.WriteInt32LittleEndian( start[4..], first );
					int at = data.AsSpan().LastIndexOf( start );
					if ( at < 0 ) throw new InvalidDataException( "An array's contents are missing." );
					at += 4;
					contents = new int[lengths.Length][];
					for ( int i = 0; i < lengths.Length; i++ )
					{
						if ( I32( at ) != first + i ) throw new InvalidDataException( "An array's contents aren't where they were expected." );
						contents[i] = new int[lengths[i]];
						for ( int j = 0; j < lengths[i]; j++ ) contents[i][j] = I32( at + 4 + j * 4 );
						at += 4 + lengths[i] * 4;
					}
					arrayContents[first] = contents;
				}
				return contents[id - first];
			}
			throw new InvalidDataException( "An array is missing." );
		}

		/// <summary>
		/// Reads the start of a section: the number of its first object, how many there are, and for each its
		/// class, a flag, an array and its name. Some sections hold objects that have no names, and no such start.
		/// </summary>
		Section ReadSection( int at )
		{
			if ( at < 0 || at + 8 > data.Length ) return null;
			int first = I32( at ), count = I32( at + 4 );
			if ( first <= 0 || count <= 0 || (long)first + count > Total ) return null;

			var names = new string[count];
			int next = at + 8;
			for ( int i = 0; i < count; i++ )
			{
				if ( next + 10 > data.Length || (uint)I32( next ) > 100000 || data[next + 4] > 1 || data[next + 9] > 1 ) return new( first, count, null, at + 8 );
				next += 9;
				try
				{
					names[i] = Text( ref next, true );
				}
				catch ( InvalidDataException )
				{
					return new( first, count, null, at + 8 );
				}
				if ( names[i] is { Length: > 256 } ) return new( first, count, null, at + 8 );
			}
			return new( first, count, names, next );
		}

		/// <summary>
		/// Finds where the section after one starts: at the number of the object that follows its last.
		/// A section without names is only taken for one if another follows it in turn.
		/// </summary>
		int FindNext( int from, int id, bool sure )
		{
			Span<byte> number = stackalloc byte[4];
			BinaryPrimitives.WriteInt32LittleEndian( number, id );
			while ( true )
			{
				int found = data.AsSpan( from ).IndexOf( number );
				if ( found < 0 ) return -1;
				from += found;
				if ( ReadSection( from ) is { } section )
				{
					if ( section.Names is not null || !sure || section.First + section.Count == Total ) return from;
					if ( FindNext( section.Body, section.First + section.Count, false ) >= 0 ) return from;
				}
				from++;
			}
		}

		/// <summary>
		/// Walks the sections on until one answers. The walk starts at the towers, which come before every
		/// class read here.
		/// </summary>
		Section Find( Func<Section, bool> wanted )
		{
			// The last section found has no end until the one after it is found.
			for ( int i = 0; i < sections.Count - (walked ? 0 : 1); i++ )
			{
				if ( wanted( sections[i] ) ) return sections[i];
			}
			while ( !walked )
			{
				Section next;
				if ( sections.Count == 0 )
				{
					next = FirstTowers();
				}
				else
				{
					var last = sections[^1];
					int at = last.First + last.Count >= Total ? -1 : FindNext( last.Body, last.First + last.Count, true );
					last.End = at < 0 ? data.Length : at;
					next = at < 0 ? null : ReadSection( at );
				}
				if ( next is null )
				{
					walked = true;
					return sections.Count > 0 && wanted( sections[^1] ) ? sections[^1] : null;
				}
				sections.Add( next );
				// A section's end is known once the next is found.
				if ( sections.Count > 1 && wanted( sections[^2] ) ) return sections[^2];
			}
			return null;
		}

		Section FirstTowers()
		{
			byte[] name = [0, 10, .. "DartMonkey"u8];
			int from = 0;
			while ( true )
			{
				int found = data.AsSpan( from ).IndexOf( name );
				if ( found < 0 ) throw new InvalidDataException( "The towers are missing." );
				from += found;
				// A section's start and the first object's class, flag and array come before its name.
				if ( ReadSection( from - 17 ) is { Names: not null } section && section.Names[0] == "DartMonkey" ) return section;
				from++;
			}
		}

		Section Class( string name ) => Find( s => s.Class == name ) ?? throw new InvalidDataException( $"No {name} was found." );
		Section Holding( int id ) => Find( s => s.Holds( id ) );

		/// <summary>
		/// Where an object's fields are, in a section whose objects each take the same room: so many bytes for
		/// a class they derive from, then so many for their own.
		/// </summary>
		int Fields( Section section, int id, int inherited, int own )
		{
			if ( section.End - section.Body != (long)(inherited + own) * section.Count ) throw new InvalidDataException( $"{section.Class} isn't laid out as expected." );
			return section.Body + inherited * section.Count + own * (id - section.First);
		}

		int[] towerBehaviours;
		Section towers;

		/// <summary>
		/// Follows a tower to its attack, the attack's weapon, and the weapon's projectile.
		/// </summary>
		public Tower ReadTower( string id )
		{
			towers ??= Find( s => true );
			if ( towerBehaviours is null )
			{
				// The first fields of every tower: the tower it is an upgrade of, its model, its behaviours and a size.
				var behaviours = new int[towers.Count];
				int at = towers.Body;
				for ( int i = 0; i < towers.Count; i++ )
				{
					Text( ref at, true );
					Text( ref at, false );
					behaviours[i] = I32( at );
					at += 8;
				}
				towerBehaviours = behaviours;
			}
			int index = Array.IndexOf( towers.Names, id );
			if ( index < 0 ) throw new InvalidDataException( "No such tower." );

			var attacks = Class( "AttackModel" );
			int attack = Array.Find( Objects( towerBehaviours[index] ), attacks.Holds );
			if ( attack == 0 ) throw new InvalidDataException( "It has no attack." );
			int fields = Fields( attacks, attack, 0, 42 );
			float range = F32( fields + 8 );
			var weapons = Objects( I32( fields ) );
			if ( weapons.Length == 0 ) throw new InvalidDataException( "Its attack has no weapon." );

			var weapon = Weapon( weapons[0] );
			var (count, spread) = Emission( weapon.Emission );
			var projectile = Projectile( weapon.Projectile );

			float speed = 0, lifespan = 0;
			Hit hit = null, blast = null;
			var damages = Class( "DamageModel" );
			var travels = Class( "TravelStraitModel" );
			foreach ( int behaviour in Objects( projectile.Behaviours ) )
			{
				if ( damages.Holds( behaviour ) ) hit = Damage( damages, behaviour, projectile );
				if ( travels.Holds( behaviour ) )
				{
					int travel = Fields( travels, behaviour, 4, 8 );
					(speed, lifespan) = (F32( travel ), F32( travel + 4 ));
				}
			}
			if ( hit is null )
			{
				// A projectile that goes off: what it goes off as is the projectile made right after it.
				var next = Projectile( weapon.Projectile + 1 );
				if ( next.Id != "Explosion" ) throw new InvalidDataException( "Its projectile does no damage." );
				foreach ( int behaviour in Objects( next.Behaviours ) )
				{
					if ( damages.Holds( behaviour ) ) blast = Damage( damages, behaviour, next );
				}
				if ( blast is null ) throw new InvalidDataException( "Its blast does no damage." );
				hit = new( 0, projectile.Pierce, projectile.Radius, 0 );
			}
			if ( !(range > 0) || !(weapon.Rate > 0) || count < 1 ) throw new InvalidDataException( "Its numbers make no sense." );
			return new( id, range, weapon.Rate, count, spread, speed, lifespan, hit, blast );
		}

		Hit Damage( Section damages, int id, (string Id, float Pierce, float Radius, int Behaviours) projectile )
		{
			int at = Fields( damages, id, 4, 21 );
			return new( F32( at ), projectile.Pierce, projectile.Radius, I32( at + 11 ) );
		}

		Dictionary<int, (int Emission, int Projectile, float Rate)> weaponFields;

		(int Emission, int Projectile, float Rate) Weapon( int id )
		{
			if ( weaponFields is null )
			{
				var section = Class( "WeaponModel" );
				var all = new Dictionary<int, (int, int, float)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = (I32( at + 8 ), I32( at + 24 ), F32( at + 34 ));
					at += 47;
					Text( ref at, true );
				}
				if ( at != section.End ) throw new InvalidDataException( "WeaponModel isn't laid out as expected." );
				weaponFields = all;
			}
			return weaponFields.TryGetValue( id, out var weapon ) ? weapon : throw new InvalidDataException( "A weapon is missing." );
		}

		Dictionary<int, (string Id, float Pierce, float Radius, int Behaviours)> projectileFields;

		(string Id, float Pierce, float Radius, int Behaviours) Projectile( int id )
		{
			if ( projectileFields is null )
			{
				var section = Class( "ProjectileModel" );
				var all = new Dictionary<int, (string, float, float, int)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					Text( ref at, false );
					var name = Text( ref at, true );
					all[section.First + i] = (name, F32( at + 4 ), F32( at + 28 ), I32( at + 19 ));
					at += 44;
					Text( ref at, true );
					at += 5;
				}
				if ( at != section.End ) throw new InvalidDataException( "ProjectileModel isn't laid out as expected." );
				projectileFields = all;
			}
			return projectileFields.TryGetValue( id, out var projectile ) ? projectile : throw new InvalidDataException( "A projectile is missing." );
		}

		/// <summary>
		/// How many projectiles a weapon lets go at once, over what angle. Only an arc is read: anything else
		/// lets go of one.
		/// </summary>
		(int Count, float Spread) Emission( int id )
		{
			var section = Holding( id );
			if ( section?.Class != "ArcEmissionModel" ) return (1, 0);
			int at = Fields( section, id, 4, 14 );
			return (I32( at + 10 ), F32( at ));
		}

		/// <summary>
		/// Finds the bloons by how each starts: its name, the bloon it is a kind of, and its model.
		/// </summary>
		public List<Bloon> ReadBloons()
		{
			byte[] red = [0, 3, .. "Red"u8, 0, 3, .. "Red"u8, 32];
			int anchor = data.AsSpan().IndexOf( red );
			if ( anchor < 0 ) throw new InvalidDataException( "The bloons are missing." );

			// Bloons follow one another. Each is found by its model, which the two names come before.
			const int Reach = 1 << 18, Fixed = 116;
			var found = new List<(Bloon Bloon, int Tags)>();
			int end = Math.Min( anchor + Reach, data.Length - Fixed - 64 );
			for ( int at = Math.Max( anchor - Reach, 64 ); at < end; at++ )
			{
				if ( data[at] != 32 || !IsModel( at + 1 ) ) continue;
				if ( NameBefore( at ) is not { } baseId || NameBefore( at - baseId.Length - 2 ) is not { } id ) continue;
				int fields = at + 33;
				Text( ref fields, false );
				float speed = F32( fields + 97 );
				int health = I32( fields + 54 );
				if ( !(speed > 0 && speed < 10000) || health <= 0 ) continue;
				found.Add( (new( id, baseId, speed, health, I32( fields + 24 ), [], [] ), I32( fields + 4 )) );
				at = fields + Fixed - 1;
			}

			var ids = new HashSet<string>();
			foreach ( var (bloon, _) in found ) ids.Add( bloon.Id );
			var tagArrays = new HashSet<int>();
			foreach ( var (_, tags) in found ) tagArrays.Add( tags );

			var bloons = new List<Bloon>();
			foreach ( var (bloon, tagsId) in found )
			{
				var tags = Strings( tagsId );
				// A bloon's first tag is the bloon it is a kind of. Bosses are tagged otherwise, and are left out.
				if ( tags is null || tags.Length == 0 || tags[0] != bloon.BaseId ) continue;

				// What a bloon lets out is listed right after its tags, if it lets anything out.
				var children = tagArrays.Contains( tagsId + 1 ) ? null : Strings( tagsId + 1 );
				if ( children is not null && !Array.TrueForAll( children, ids.Contains ) ) children = null;
				bloons.Add( bloon with { Tags = tags, Children = children ?? [] } );
			}
			if ( !bloons.Exists( b => b.Id == "Red" ) ) throw new InvalidDataException( "The bloons aren't laid out as expected." );
			return bloons;
		}

		bool IsModel( int at )
		{
			for ( int i = 0; i < 32; i++ )
			{
				byte c = data[at + i];
				if ( !(c is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f') ) return false;
			}
			return true;
		}

		/// <summary>
		/// The name that ends right before a place, if one does.
		/// </summary>
		string NameBefore( int end )
		{
			for ( int length = 1; length <= 48 && end - length - 2 >= 0; length++ )
			{
				byte c = data[end - length];
				if ( !(c is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z') ) return null;
				if ( data[end - length - 1] == length && data[end - length - 2] == 0 ) return Encoding.ASCII.GetString( data, end - length, length );
			}
			return null;
		}
	}
}
