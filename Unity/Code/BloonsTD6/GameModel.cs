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
	/// How a weapon lets its projectiles go: one, so many evenly over an angle, so many anywhere within an
	/// angle, or so many side by side over a width.
	/// </summary>
	public enum Emit { Single, Arc, Random, Parallel }

	public sealed record Emission( Emit Kind, int Count, float Spread )
	{
		public static readonly Emission One = new( Emit.Single, 1, 0 );
	}

	/// <summary>
	/// When a projectile makes another: on touching a bloon, or when it is used up or its time is out.
	/// </summary>
	public enum When { Contact, Spent }

	public sealed record Made( When When, Emission Emission, Projectile Projectile );

	/// <summary>
	/// What a weapon lets go. Distances are in the game's units, times in seconds.
	/// </summary>
	public sealed class Projectile
	{
		public string Id, Display;

		/// <summary>
		/// How many bloons it can hit, and how near its centre one has to come.
		/// </summary>
		public float Pierce, Radius;

		/// <summary>
		/// <see cref="CantPop"/> is the bloon immunities that stop its damage.
		/// </summary>
		public bool Damages;
		public float Damage;
		public int CantPop;

		/// <summary>
		/// A projectile with a speed flies straight for its lifespan. Without one it stays where it is made
		/// for its <see cref="Age"/>, unless it is thrown to where it is aimed in <see cref="LobTime"/>, or
		/// lands there at once.
		/// </summary>
		public float Speed, Lifespan, Age, LobTime, Spin;
		public bool Instant, Lobbed, Homing, Returns;

		/// <summary>
		/// What is left of the speed of a bloon it touches, and for how long.
		/// </summary>
		public float SlowTo = 1, SlowFor;
		public bool Freezes, SlowsBlimps;

		public bool SeesCamo;
		public List<Made> Makes = [];

		/// <summary>
		/// Whether it is thrown to lie where it lands until bloons come to it, as spikes do.
		/// </summary>
		public bool Waits => Lobbed && Damages && Age > Brief;

		/// <summary>
		/// A projectile that stays where it is no longer than this goes off at once.
		/// </summary>
		public const float Brief = 0.5f;

		/// <summary>
		/// Whether it does anything to a bloon, itself or by what it makes.
		/// </summary>
		public bool Useful => Damages || SlowFor > 0 || Makes.Count > 0;
	}

	public sealed record Weapon( float Interval, Emission Emission, Projectile Projectile );
	public sealed record Attack( float Range, Weapon[] Weapons, bool SeesCamo );

	/// <summary>
	/// A tower as it is at one step of its upgrades. <see cref="Display"/> names its model, and
	/// <see cref="Aircraft"/> that of what it flies, if it flies anything.
	/// </summary>
	public sealed record Tower( string Id, string Display, string Aircraft, Attack[] Attacks );

	/// <summary>
	/// A tower that can be upgraded: a monkey, or a hero, which has levels instead of paths.
	/// </summary>
	public sealed record Family( string Id, bool Hero );

	/// <summary>
	/// Bloons of one kind sent evenly over a time, in seconds from the start of the round.
	/// </summary>
	public readonly record struct Group( string Bloon, int Count, float Start, float Duration );

	public Dictionary<string, Bloon> Bloons { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Tower> Towers { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<Group[]> Rounds { get; } = [];
	public List<Family> Families { get; } = [];

	/// <summary>
	/// The name of the upgrade that makes each tower, by the tower's name.
	/// </summary>
	public Dictionary<string, string> Upgrades { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The tower a name is a step of, or null if it isn't one: DartMonkey of DartMonkey-210, Quincy of Quincy 7.
	/// </summary>
	public static string FamilyOf( string name )
	{
		int dash = name.Length - 4;
		if ( dash > 0 && name[dash] == '-' && char.IsDigit( name[dash + 1] ) && char.IsDigit( name[dash + 2] ) && char.IsDigit( name[dash + 3] ) ) return name[..dash];
		int space = name.LastIndexOf( ' ' );
		if ( space > 0 && int.TryParse( name.AsSpan( space + 1 ), out _ ) ) return name[..space];
		return name.Contains( '-' ) || name.Contains( ' ' ) ? null : name;
	}

	/// <summary>
	/// The bloon immunities, as the model numbers them.
	/// </summary>
	public const int Lead = 1, Black = 2, White = 4, Purple = 8, Frozen = 16;

	/// <summary>
	/// Reads what it can. A part whose layout isn't the one known is left out, and what went wrong with it
	/// is added to <paramref name="problems"/>.
	/// </summary>
	public static GameModel Read( byte[] model, UnityStruct roundSet, List<string> problems )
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
		try
		{
			reader.ReadTowers( game, problems );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
		{
			problems.Add( $"towers: {e.Message}" );
		}
		return game;
	}

	/// <summary>
	/// Objects of one class, numbered from <see cref="First"/>. Each has a name, then the fields of each class
	/// it derives from are kept together, for all the objects in turn, from <see cref="Body"/> on.
	/// </summary>
	sealed record Section( int First, int Count, string[] Names, int Body, int Type )
	{
		public int End;

		/// <summary>
		/// The class, where it is known for sure: by a name, or by its number.
		/// </summary>
		public string Known;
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
					var start = end < 0 ? name : name[..end];
					// Some objects are named for what they do. A class's name is one word that ends in Model.
					if ( start.EndsWith( "Model" ) && start.AsSpan().IndexOfAny( ' ', ':', '-' ) < 0 ) return start;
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

			// The behaviours of towers and projectiles, then the weapons of attacks, then filters and two more.
			for ( int i = 0; i < 5; i++ ) Lengths( ref at, ref id );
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
			if ( id <= 0 ) return [];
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
				if ( next + 10 > data.Length || (uint)I32( next ) > 100000 || data[next + 4] > 1 || data[next + 9] > 1 ) return new( first, count, null, at + 8, -1 );
				next += 9;
				try
				{
					names[i] = Text( ref next, true );
				}
				catch ( InvalidDataException )
				{
					return new( first, count, null, at + 8, -1 );
				}
				if ( names[i] is { Length: > 256 } ) return new( first, count, null, at + 8, -1 );
			}
			return new( first, count, names, next, I32( at + 8 ) );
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

		// Classes none of whose objects are named, told by how far their number is from that of a class
		// whose objects are: the game numbers its classes in the order of their names.
		static readonly (string Class, string Near, int Apart)[] Unnamed =
		[
			("AttackFilterModel", "AttackModel", 3),
			("FilterInvisibleModel", "FilterGlueLevelModel", 2),
			("FilterInvisibleSubIntelModel", "FilterGlueLevelModel", 3),
			("EmissionWithOffsetsModel", "EmissionOverTimeModel", 1),
			("RandomArcEmissionModel", "SingleEmissionModel", -8),
			("RandomEmissionModel", "SingleEmissionModel", -7),
			("InstantDamageEmissionModel", "EmissionOverTimeModel", 4),
			("ParallelEmissionModel", "SingleEmissionModel", -11),
			("InstantModel", "KeepInBoundsModel", -2),
			("TrackTargetModel", "TravelCurvyModel", -6),
			("FollowPathModel", "FreezeModel", -1),
			("RotateModel", "ScaleDamageWithTimeModel", -2),
			("FireWhenAlternateWeaponIsReadyModel", "EjectEffectModel", 7)
		];

		Dictionary<string, Section> byClass;
		readonly HashSet<string> complaints = [];

		void WalkAll()
		{
			if ( byClass is not null ) return;
			Find( s => false );
			var classes = new Dictionary<string, Section>();
			var byType = new Dictionary<int, Section>();
			foreach ( var section in sections )
			{
				if ( section.Names is null ) continue;
				byType.TryAdd( section.Type, section );
				if ( section.Class is { } name ) classes.TryAdd( name, section );
			}
			foreach ( var (name, near, apart) in Unnamed )
			{
				if ( classes.ContainsKey( name ) || !classes.TryGetValue( near, out var known ) ) continue;
				if ( byType.TryGetValue( known.Type + apart, out var section ) && section.Class is null ) classes[name] = section;
			}
			foreach ( var (name, section) in classes ) section.Known = name;
			byClass = classes;
		}

		Section Class( string name )
		{
			WalkAll();
			return byClass.GetValueOrDefault( name ) ?? throw new InvalidDataException( $"No {name} was found." );
		}

		/// <summary>
		/// The section an object is in. They follow one another by number.
		/// </summary>
		Section Holding( int id )
		{
			WalkAll();
			int low = 0, high = sections.Count - 1;
			while ( low <= high )
			{
				int middle = (low + high) / 2;
				var section = sections[middle];
				if ( id < section.First ) high = middle - 1;
				else if ( id >= section.First + section.Count ) low = middle + 1;
				else return section;
			}
			return null;
		}

		/// <summary>
		/// Where an object's own fields are, in a section whose objects each take the same room. The fields of
		/// each class it derives from come first, for every object: <paramref name="inherited"/> bytes each.
		/// </summary>
		int Fields( Section section, int id, int inherited, int own )
		{
			if ( section.End - section.Body != (long)(inherited + own) * section.Count ) throw new InvalidDataException( $"{section.Known ?? section.Class} isn't laid out as expected." );
			return section.Body + inherited * section.Count + own * (id - section.First);
		}

		/// <summary>
		/// Reads every tower that can be upgraded, as it is at each step, and the name of each upgrade.
		/// </summary>
		public void ReadTowers( GameModel game, List<string> problems )
		{
			var towers = Find( s => true );
			var fields = new (string Display, int Behaviours)[towers.Count];
			int at = towers.Body;
			for ( int i = 0; i < towers.Count; i++ )
			{
				// The first fields of every tower: the tower it is an upgrade of, its model, its behaviours and a size.
				Text( ref at, true );
				string display = Text( ref at, false );
				fields[i] = (display, I32( at ));
				at += 8;
			}

			var index = new Dictionary<string, int>();
			for ( int i = 0; i < towers.Count; i++ )
			{
				if ( towers.Names[i] is { Length: > 0 } name ) index.TryAdd( name, i );
			}
			foreach ( var name in towers.Names )
			{
				if ( name is null ) continue;
				// A tower with upgrades is named again with the step it is at down each of three paths.
				// A hero is named again with its level.
				bool hero = name.EndsWith( " 2" );
				if ( !hero && !name.EndsWith( "-100" ) ) continue;
				string id = name[..^(hero ? 2 : 4)];
				if ( index.ContainsKey( id ) && !game.Families.Exists( f => f.Id == id ) ) game.Families.Add( new( id, hero ) );
			}

			foreach ( var (name, i) in index )
			{
				if ( FamilyOf( name ) is not { } family || !game.Families.Exists( f => f.Id == family ) ) continue;
				try
				{
					var attacks = new List<Attack>();
					string aircraft = null;
					foreach ( int behaviour in Objects( fields[i].Behaviours ) )
					{
						if ( ReadAttack( behaviour ) is { } attack ) attacks.Add( attack );
						if ( Holding( behaviour ) is { Known: "AirUnitModel" } flown ) aircraft = Aircraft( flown, behaviour );
					}
					game.Towers[name] = new( name, fields[i].Display, aircraft, [.. attacks] );
				}
				catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
				{
					complaints.Add( $"{family}: {e.Message}" );
				}
			}

			try
			{
				var paths = Class( "UpgradePathModel" );
				at = paths.Body;
				for ( int i = 0; i < paths.Count; i++ )
				{
					string tower = Text( ref at, true ), upgrade = Text( ref at, true );
					if ( tower is not null && upgrade is not null ) game.Upgrades.TryAdd( tower, upgrade );
				}
				if ( at != paths.End ) throw new InvalidDataException( "UpgradePathModel isn't laid out as expected." );
			}
			catch ( Exception e ) when ( e is InvalidDataException or IndexOutOfRangeException or ArgumentException )
			{
				game.Upgrades.Clear();
				complaints.Add( $"upgrade names: {e.Message}" );
			}
			problems.AddRange( complaints );
		}

		Dictionary<int, string> aircraft;

		/// <summary>
		/// The model of what a tower flies. These hold the model's name, so they aren't all the same size.
		/// </summary>
		string Aircraft( Section section, int id )
		{
			if ( aircraft is null )
			{
				var all = new Dictionary<int, string>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					at += 4;
					all[section.First + i] = Text( ref at, false );
					at += 18;
				}
				if ( at != section.End ) throw new InvalidDataException( "AirUnitModel isn't laid out as expected." );
				aircraft = all;
			}
			return aircraft.GetValueOrDefault( id );
		}

		// An attack's own fields, and those an aircraft's attack adds to them.
		const int AttackSize = 42, AirAttackSize = 4;

		Attack ReadAttack( int id )
		{
			var section = Holding( id );
			int at;
			if ( section?.Known == "AttackModel" ) at = Fields( section, id, 0, AttackSize );
			else if ( section?.Known == "AttackAirUnitModel" ) at = section.Body + AttackSize * (id - section.First);
			else return null;
			if ( section.End - section.Body != (long)(AttackSize + (section.Known == "AttackModel" ? 0 : AirAttackSize)) * section.Count ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );

			float range = F32( at + 8 );
			bool seesCamo = true;
			foreach ( int behaviour in Objects( I32( at + 4 ) ) )
			{
				if ( Holding( behaviour ) is { Known: "AttackFilterModel" } filter && HidesCamo( I32( Fields( filter, behaviour, 0, 4 ) ) ) ) seesCamo = false;
			}

			var weapons = new List<Weapon>();
			foreach ( int weapon in Objects( I32( at ) ) )
			{
				var (emission, projectile, rate, behaviours) = WeaponFields( weapon );
				// A weapon that stands in for another, when that one can't bear on the target, isn't one more weapon.
				if ( Array.Exists( Objects( behaviours ), b => Holding( b ) is { Known: "FireWhenAlternateWeaponIsReadyModel" } other && Fields( other, b, 0, 4 ) > 0 ) ) continue;
				if ( !(rate > 0) || ReadProjectile( projectile, 0 ) is not { } thrown || !thrown.Useful ) continue;
				var let = ReadEmission( emission, out bool instant );
				if ( instant ) thrown.Instant = true;
				weapons.Add( new( rate, let, thrown ) );
			}
			return weapons.Count == 0 || !(range > 0) ? null : new( range, [.. weapons], seesCamo );
		}

		/// <summary>
		/// Whether a list of filters keeps camo bloons from being seen.
		/// </summary>
		bool HidesCamo( int filters )
		{
			foreach ( int filter in Objects( filters ) )
			{
				var section = Holding( filter );
				if ( section?.Known == "FilterInvisibleModel" && data[Fields( section, filter, 0, 2 )] != 0 ) return true;
				// A submarine sees camo bloons only where another tower does.
				if ( section?.Known == "FilterInvisibleSubIntelModel" ) return true;
			}
			return false;
		}

		Dictionary<int, (int Emission, int Projectile, float Rate, int Behaviours)> weaponFields;

		(int Emission, int Projectile, float Rate, int Behaviours) WeaponFields( int id )
		{
			if ( weaponFields is null )
			{
				var section = Class( "WeaponModel" );
				var all = new Dictionary<int, (int, int, float, int)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = (I32( at + 8 ), I32( at + 24 ), F32( at + 34 ), I32( at + 30 ));
					at += 47;
					Text( ref at, true );
				}
				if ( at != section.End ) throw new InvalidDataException( "WeaponModel isn't laid out as expected." );
				weaponFields = all;
			}
			return weaponFields.TryGetValue( id, out var weapon ) ? weapon : throw new InvalidDataException( "A weapon is missing." );
		}

		Dictionary<int, (string Display, string Id, float Pierce, float Radius, int Behaviours, int Filters)> projectileFields;
		readonly Dictionary<int, Projectile> projectiles = [];

		// A projectile can make another, which can make another: never this many deep.
		const int Deepest = 6;

		Projectile ReadProjectile( int id, int depth )
		{
			if ( projectiles.TryGetValue( id, out var known ) ) return known;
			if ( depth > Deepest ) return null;
			if ( projectileFields is null )
			{
				var section = Class( "ProjectileModel" );
				var all = new Dictionary<int, (string, string, float, float, int, int)>();
				int at = section.Body;
				for ( int i = 0; i < section.Count; i++ )
				{
					string display = Text( ref at, false );
					var name = Text( ref at, true );
					all[section.First + i] = (display, name, F32( at + 4 ), F32( at + 28 ), I32( at + 19 ), I32( at + 15 ));
					at += 44;
					Text( ref at, true );
					at += 5;
				}
				if ( at != section.End ) throw new InvalidDataException( "ProjectileModel isn't laid out as expected." );
				projectileFields = all;
			}
			if ( !projectileFields.TryGetValue( id, out var fields ) ) return null;

			var projectile = new Projectile { Id = fields.Id, Display = fields.Display, Pierce = fields.Pierce, Radius = fields.Radius, SeesCamo = !HidesCamo( fields.Filters ) };
			projectiles[id] = projectile;
			foreach ( int behaviour in Objects( fields.Behaviours ) )
			{
				var section = Holding( behaviour );
				try
				{
					ReadBehaviour( projectile, section, behaviour, depth );
				}
				catch ( InvalidDataException e )
				{
					complaints.Add( e.Message );
				}
			}
			return projectile;
		}

		// Every projectile behaviour starts with which pass of collisions it takes part in.
		const int Pass = 4;

		void ReadBehaviour( Projectile projectile, Section section, int id, int depth )
		{
			int at;
			switch ( section?.Known )
			{
				case "DamageModel":
					at = Fields( section, id, Pass, 21 );
					projectile.Damages = true;
					projectile.Damage = F32( at );
					projectile.CantPop = I32( at + 11 );
					break;
				case "TravelStraitModel":
					at = Fields( section, id, Pass, 8 );
					projectile.Speed = F32( at );
					projectile.Lifespan = F32( at + 4 );
					break;
				case "AgeModel":
					projectile.Age = F32( Fields( section, id, Pass, 13 ) + 5 );
					break;
				case "InstantModel":
					Fields( section, id, Pass, 3 );
					projectile.Instant = true;
					break;
				case "ArriveAtTargetModel":
					projectile.Lobbed = true;
					projectile.LobTime = F32( Fields( section, id, Pass, 30 ) );
					break;
				case "TrackTargetModel":
					Fields( section, id, Pass, 18 );
					projectile.Homing = true;
					break;
				case "FollowPathModel":
					projectile.Returns = true;
					break;
				case "RotateModel":
					projectile.Spin = F32( Fields( section, id, Pass, 4 ) );
					break;
				case "ProjectileFilterModel":
					if ( HidesCamo( I32( Fields( section, id, Pass, 4 ) ) ) ) projectile.SeesCamo = false;
					break;
				case "CreateProjectileOnContactModel":
					Makes( projectile, When.Contact, Fields( section, id, Pass, 16 ), depth );
					break;
				case "CreateProjectileOnExhaustFractionModel":
					Makes( projectile, When.Spent, Fields( section, id, Pass, 19 ), depth );
					break;
				case "CreateProjectileOnExpireModel":
					Makes( projectile, When.Spent, Fields( section, id, Pass, 10 ), depth );
					break;
				case "CreateProjectileOnExhaustPierceModel":
					if ( MadeOnPierce( section, id ) is { } made ) Makes( projectile, When.Contact, made, depth );
					break;
				case "FreezeModel":
					if ( Holds( section, id ) is var (frozenFor, _, blimps) )
					{
						projectile.SlowTo = 0;
						projectile.SlowFor = frozenFor;
						projectile.Freezes = true;
						projectile.SlowsBlimps = blimps;
					}
					break;
				case "SlowModel":
					if ( Holds( section, id ) is var (slowFor, slowTo, _) && !projectile.Freezes )
					{
						projectile.SlowTo = slowTo;
						projectile.SlowFor = slowFor;
					}
					break;
			}
		}

		void Makes( Projectile projectile, When when, int at, int depth )
		{
			if ( ReadProjectile( I32( at ), depth + 1 ) is not { Useful: true } made ) return;
			projectile.Makes.Add( new( when, ReadEmission( I32( at + 4 ), out _ ), made ) );
		}

		Dictionary<int, int> madeOnPierce;

		/// <summary>
		/// Where the projectile and emission are of one made as pierce runs out. These hold a model's name,
		/// so they aren't all the same size.
		/// </summary>
		int? MadeOnPierce( Section section, int id )
		{
			if ( madeOnPierce is null )
			{
				var all = new Dictionary<int, int>();
				int at = section.Body + Pass * section.Count;
				for ( int i = 0; i < section.Count; i++ )
				{
					all[section.First + i] = at;
					at += 21;
					Text( ref at, false );
					at += 6;
				}
				if ( at != section.End ) throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
				madeOnPierce = all;
			}
			return madeOnPierce.TryGetValue( id, out int found ) ? found : null;
		}

		readonly Dictionary<Section, Dictionary<int, (float Lasts, float Speed, bool Blimps)>> holds = [];

		/// <summary>
		/// What a freeze or a slow does: how long it lasts, what it leaves of a bloon's speed, and whether
		/// it takes a blimp. Their objects aren't all the same size, so the section is read through once.
		/// </summary>
		(float Lasts, float Speed, bool Blimps)? Holds( Section section, int id )
		{
			if ( !holds.TryGetValue( section, out var all ) )
			{
				holds[section] = all = [];
				bool freeze = section.Known == "FreezeModel";
				// The pass of each comes first, then the overlay each shows, then the rest of each.
				int at = section.Body + Pass * section.Count;
				for ( int i = 0; i < section.Count; i++ ) Text( ref at, true );
				for ( int i = 0; i < section.Count; i++ )
				{
					if ( freeze )
					{
						at += 8;
						Text( ref at, true );
						bool blimps = data[at + 9] != 0;
						all[section.First + i] = (F32( at + 17 ), 0, blimps);
						at += 21;
					}
					else
					{
						at += 21;
						Text( ref at, true );
						all[section.First + i] = (F32( at + 1 ), F32( at + 5 ), false);
						at += 15;
					}
				}
				if ( at != section.End )
				{
					all.Clear();
					throw new InvalidDataException( $"{section.Known} isn't laid out as expected." );
				}
			}
			return all.TryGetValue( id, out var hold ) ? hold : null;
		}

		/// <summary>
		/// How many projectiles a weapon lets go at once, and how they are spread. A way of letting go that
		/// isn't read lets go of one.
		/// </summary>
		Emission ReadEmission( int id, out bool instant )
		{
			var section = Holding( id );
			instant = section?.Known == "InstantDamageEmissionModel";
			try
			{
				// Every emission starts with its behaviours.
				const int Start = 4;
				int at;
				switch ( section?.Known )
				{
					case "ArcEmissionModel":
						at = Fields( section, id, Start, 14 );
						return new( Emit.Arc, I32( at + 10 ), F32( at ) );
					case "RandomArcEmissionModel":
						if ( section.End - section.Body != (Start + 14 + 8) * (long)section.Count ) break;
						at = section.Body + Start * section.Count + 14 * (id - section.First);
						return new( Emit.Random, I32( at + 10 ), F32( at ) );
					case "RandomEmissionModel":
						at = Fields( section, id, Start, 26 );
						return new( Emit.Random, I32( at + 4 ), F32( at ) );
					case "ParallelEmissionModel":
						at = Fields( section, id, Start, 17 );
						return new( Emit.Parallel, I32( at + 8 ), F32( at ) );
					case "EmissionWithOffsetsModel":
						at = Fields( section, id, Start, 14 );
						return new( Emit.Parallel, I32( at + 4 ), 0 );
				}
			}
			catch ( InvalidDataException e )
			{
				complaints.Add( e.Message );
			}
			return Emission.One;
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
