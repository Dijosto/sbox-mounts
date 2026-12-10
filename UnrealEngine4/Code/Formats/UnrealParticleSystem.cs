using System;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// A value of a particle module as cooking leaves it: a table of entries over time, each entry one value
/// or a low and a high one to pick between.
/// </summary>
sealed class UnrealDistribution
{
	readonly float[] values;
	readonly int stride;
	readonly float timeScale;
	readonly float timeBias;

	/// <summary>
	/// How many numbers make one value: one for a float, three for a vector.
	/// </summary>
	public int Channels { get; }

	/// <summary>
	/// How many entries the table holds over time. One is a value that never changes.
	/// </summary>
	public int Entries { get; }

	/// <summary>
	/// Whether each entry is a low and a high value to pick between.
	/// </summary>
	public bool Ranged { get; }

	UnrealDistribution( float[] values, int entries, int stride, int channels, bool ranged, float timeScale, float timeBias )
	{
		this.values = values;
		this.stride = stride;
		this.timeScale = timeScale;
		this.timeBias = timeBias;
		Entries = entries;
		Channels = channels;
		Ranged = ranged;
	}

	/// <summary>
	/// Reads the table of a module's value, or null if it has none.
	/// </summary>
	public static UnrealDistribution Read( UnrealProperties raw )
	{
		if ( raw?.Struct( "Table" ) is not { } table ) return null;
		var source = table.Array( "Values" );
		int entries = table.Int( "EntryCount" );
		int stride = table.Int( "EntryStride" );
		if ( entries <= 0 || stride <= 0 || source.Length < entries * stride ) return null;

		// An operation past the first picks between two values kept side by side in each entry.
		bool ranged = table.Int( "Op" ) > 1 && table.Int( "SubEntryStride" ) > 0 && table.Int( "SubEntryStride" ) * 2 <= stride;
		var values = new float[entries * stride];
		for ( int i = 0; i < values.Length; i++ ) values[i] = Convert.ToSingle( source[i] );
		return new UnrealDistribution( values, entries, stride, ranged ? table.Int( "SubEntryStride" ) : stride, ranged, table.Float( "TimeScale" ), table.Float( "TimeBias" ) );
	}

	/// <summary>
	/// The time an entry stands at.
	/// </summary>
	public float Time( int entry ) => timeScale > 0 ? timeBias + entry / timeScale : timeBias;

	/// <summary>
	/// One number of an entry: of its low value, or of its high one.
	/// </summary>
	public float Entry( int entry, int channel, bool high = false )
	{
		channel = Math.Min( channel, Channels - 1 );
		return values[entry * stride + (high && Ranged ? Channels : 0) + channel];
	}

	/// <summary>
	/// One number of the value at a time, between the entries either side of it.
	/// </summary>
	public float At( float time, int channel, bool high = false )
	{
		if ( Entries == 1 || timeScale <= 0 ) return Entry( 0, channel, high );
		float at = Math.Clamp( (time - timeBias) * timeScale, 0, Entries - 1 );
		int first = Math.Min( (int)at, Entries - 2 );
		float a = Entry( first, channel, high ), b = Entry( first + 1, channel, high );
		return a + (b - a) * (at - first);
	}

	/// <summary>
	/// The largest size any number of the table reaches.
	/// </summary>
	public float Peak
	{
		get
		{
			float peak = 0;
			foreach ( float value in values ) peak = Math.Max( peak, Math.Abs( value ) );
			return peak;
		}
	}
}

/// <summary>
/// A Cascade particle system: emitters, each a list of modules that shape its particles.
/// </summary>
sealed class UnrealParticleSystem
{
	public List<Emitter> Emitters { get; } = [];

	public sealed class Emitter
	{
		public string Name { get; init; }

		/// <summary>
		/// The module every emitter has: its material, how long it runs and how its particles face.
		/// </summary>
		public UnrealProperties Required { get; init; }

		/// <summary>
		/// What the emitter's particles are when they aren't sprites, by the class of the module that says so.
		/// </summary>
		public string Type { get; init; }

		public UnrealProperties TypeData { get; init; }

		public List<(string Class, UnrealProperties Properties)> Modules { get; } = [];

		/// <summary>
		/// The first module of a class, or null.
		/// </summary>
		public UnrealProperties Module( string type )
		{
			foreach ( var (name, properties) in Modules )
				if ( name == type ) return properties;
			return null;
		}

		/// <summary>
		/// A value of the first module of a class.
		/// </summary>
		public UnrealDistribution Value( string type, string name ) => UnrealDistribution.Read( Module( type )?.Struct( name ) );
	}

	/// <summary>
	/// Reads a system's emitters at their finest level of detail, leaving out those switched off.
	/// </summary>
	public static UnrealParticleSystem Read( UnrealExport system )
	{
		var content = system.Content;
		var made = new UnrealParticleSystem();
		foreach ( var entry in system.Properties().Array( "Emitters" ) )
		{
			if ( entry is not UnrealObject reference || content.Resolve( reference ) is not { } source ) continue;
			var emitter = source.Properties();
			var levels = emitter.Array( "LODLevels" );
			if ( levels.Length == 0 || levels[0] is not UnrealObject first || content.Resolve( first ) is not { } level ) continue;
			var lod = level.Properties();
			if ( !lod.Bool( "bEnabled", true ) ) continue;
			if ( content.Resolve( lod.Object( "RequiredModule" ) ) is not { } required ) continue;

			var type = content.Resolve( lod.Object( "TypeDataModule" ) );
			var read = new Emitter
			{
				Name = emitter.String( "EmitterName" ) ?? source.Name,
				Required = required.Properties(),
				Type = type?.Class,
				TypeData = type?.Properties()
			};
			var spawn = content.Resolve( lod.Object( "SpawnModule" ) );
			if ( spawn is not null ) read.Modules.Add( (spawn.Class, spawn.Properties()) );
			foreach ( var module in lod.Array( "Modules" ) )
			{
				if ( module is not UnrealObject { IsNull: false } part || content.Resolve( part ) is not { } found ) continue;
				if ( spawn is not null && found.Path == spawn.Path ) continue;
				var properties = found.Properties();
				if ( properties.Bool( "bEnabled", true ) ) read.Modules.Add( (found.Class, properties) );
			}
			made.Emitters.Add( read );
		}
		return made;
	}
}
