using System;
using System.Buffers.Binary;
using System.IO;

namespace UnrealEngine4.Formats;

/// <summary>
/// An animation sequence's cooked keys: for each track, a bone of its skeleton placed against the
/// bone's parent over the sequence's frames. Positions are in Unreal's centimetres, with its axes.
/// </summary>
internal sealed class UnrealAnimation
{
	// How keys are spaced in time.
	const int ConstantKeys = 0, VariableKeys = 1, PerTrack = 2;

	// How a key's numbers are packed.
	const int Raw = 0, Float96 = 1, Fixed48 = 2, IntervalFixed32 = 3, Fixed32 = 4, Float32 = 5, Identity = 6;

	/// <summary>
	/// A bone's place at one frame. A part the track doesn't key is null: the bone keeps its resting value.
	/// </summary>
	internal readonly record struct Key( Vector3? Position, Vector4? Rotation, Vector3? Scale );

	public UnrealProperties Properties { get; }
	public int FrameCount { get; }
	public float Length { get; }
	public UnrealObject Skeleton { get; }

	/// <summary>
	/// The bone of the skeleton each track moves.
	/// </summary>
	public int[] TrackBones { get; } = [];
	public int KeyFormat { get; }
	public int TranslationFormat { get; }
	public int RotationFormat { get; }
	public int ScaleFormat { get; }

	/// <summary>
	/// Whether the keys are offsets to lay over another pose, not a pose themselves.
	/// </summary>
	public bool Additive => Properties.String( "AdditiveAnimType", "AAT_None" ) != "AAT_None";
	public bool HasKeys => stream.Length > 0;

	readonly int[] trackOffsets = [], scaleOffsets = [];
	readonly int scaleStrip;
	readonly byte[] stream = [];

	// Where each part of each track starts in the stream, when its offsets don't say.
	readonly int[] sequential;

	public UnrealAnimation( UnrealExport export )
	{
		var reader = export.Open();
		Properties = UnrealProperties.Read( reader );
		FrameCount = Properties.Int( "NumFrames" );
		Length = Properties.Float( "SequenceLength" );
		Skeleton = Properties.Object( "Skeleton" );
		if ( reader.ReadBool32() ) reader.Skip( 16 ); // Object GUID
		reader.Skip( 16 ); // The skeleton's GUID
		reader.Skip( 2 ); // Strip flags
		if ( !reader.ReadBool32() ) return; // No compressed keys

		KeyFormat = reader.ReadByte();
		TranslationFormat = reader.ReadByte();
		RotationFormat = reader.ReadByte();
		ScaleFormat = reader.ReadByte();
		trackOffsets = reader.ReadArray<int>( reader.ReadInt32() );
		scaleOffsets = reader.ReadArray<int>( reader.ReadInt32() );
		scaleStrip = reader.ReadInt32();
		TrackBones = reader.ReadArray<int>( reader.ReadInt32() );
		UnrealProperties.Read( reader ); // Curves
		reader.Skip( 4 ); // Size of the keys before compression
		stream = reader.ReadSpan( reader.ReadInt32() ).ToArray();

		// A stream of tracks packed one by one, when it has scale keys, is saved in the order it is
		// read (each track's translation, rotation, then scale) whatever its offsets say.
		if ( KeyFormat == PerTrack && scaleOffsets.Length > 0 )
		{
			sequential = new int[TrackBones.Length * 3];
			int at = 0;
			for ( int track = 0; track < TrackBones.Length; track++ )
			{
				for ( int part = 0; part < 3; part++ )
				{
					int offset = part == 2 ? scaleOffsets[track * scaleStrip] : trackOffsets[track * 2 + part];
					sequential[track * 3 + part] = offset < 0 ? -1 : at;
					if ( offset >= 0 ) at += PerTrackSize( at, part == 1 );
				}
			}
		}
	}

	/// <summary>
	/// Every track's key at a frame.
	/// </summary>
	public Key[] Sample( int frame )
	{
		var keys = new Key[TrackBones.Length];
		float time = FrameCount > 1 ? Math.Clamp( frame / (float)(FrameCount - 1), 0, 1 ) : 0;
		for ( int track = 0; track < keys.Length; track++ )
			keys[track] = KeyFormat == PerTrack ? SamplePerTrack( track, time ) : SampleUniform( track, time );
		return keys;
	}

	// Tracks that share one format for each of translation, rotation and scale.
	Key SampleUniform( int track, float time )
	{
		Vector3? position = null, scale = null;
		Vector4? rotation = null;
		int count = trackOffsets[track * 4 + 1];
		if ( count > 0 ) position = Vector( trackOffsets[track * 4], count, count == 1 ? Raw : TranslationFormat, time );
		count = trackOffsets[track * 4 + 3];
		if ( count > 0 ) rotation = Quaternion( trackOffsets[track * 4 + 2], count, count == 1 ? Float96 : RotationFormat, time );
		if ( scaleOffsets.Length > 0 && scaleStrip == 2 )
		{
			count = scaleOffsets[track * 2 + 1];
			if ( count > 0 ) scale = Vector( scaleOffsets[track * 2], count, count == 1 ? Raw : ScaleFormat, time );
		}
		return new Key( position, rotation, scale );
	}

	Vector3 Vector( int offset, int count, int format, float time )
	{
		int bounds = format == IntervalFixed32 && count > 1 ? offset : -1;
		int keys = bounds < 0 ? offset : offset + 24;
		int size = format switch { Raw or Float96 => 12, Fixed48 => 6, IntervalFixed32 => 4, _ => 0 };
		var (first, second, blend) = Keys( keys + count * size, count, time );
		var a = ReadVector( keys + first * size, format, 7, bounds );
		return first == second ? a : Vector3.Lerp( a, ReadVector( keys + second * size, format, 7, bounds ), blend );
	}

	Vector4 Quaternion( int offset, int count, int format, float time )
	{
		int bounds = format == IntervalFixed32 && count > 1 ? offset : -1;
		int keys = bounds < 0 ? offset : offset + 24;
		int size = format switch { Raw => 16, Float96 => 12, Fixed48 => 6, IntervalFixed32 or Fixed32 or Float32 => 4, _ => 0 };
		var (first, second, blend) = Keys( keys + count * size, count, time );
		var a = ReadQuaternion( keys + first * size, format, 7, bounds );
		return first == second ? a : Blend( a, ReadQuaternion( keys + second * size, format, 7, bounds ), blend );
	}

	/// <summary>
	/// The two keys a time falls between and how far it is from the first to the second. Keys are spread evenly
	/// over the sequence unless a table after them, on a four-byte boundary, gives each key's frame.
	/// </summary>
	(int First, int Second, float Blend) Keys( int table, int count, float time, bool? tabled = null )
	{
		if ( count <= 1 ) return (0, 0, 0);
		if ( !(tabled ?? KeyFormat == VariableKeys) )
		{
			float at = time * (count - 1);
			int key = Math.Min( (int)at, count - 1 );
			return (key, Math.Min( key + 1, count - 1 ), at - key);
		}

		table = (table + 3) & ~3;
		bool wide = FrameCount > 255;
		int Frame( int key ) => wide ? BinaryPrimitives.ReadUInt16LittleEndian( stream.AsSpan( table + key * 2 ) ) : stream[table + key];
		float frame = time * (FrameCount - 1);
		int low = 0, high = count - 1;
		while ( low < high )
		{
			int middle = (low + high + 1) / 2;
			if ( Frame( middle ) <= frame ) low = middle;
			else high = middle - 1;
		}
		if ( low >= count - 1 ) return (count - 1, count - 1, 0);
		int from = Frame( low ), to = Frame( low + 1 );
		return (low, low + 1, to > from ? Math.Clamp( (frame - from) / (to - from), 0, 1 ) : 0);
	}

	// Tracks that each begin with a header naming their own format.
	Key SamplePerTrack( int track, float time )
	{
		Vector3? position = null, scale = null;
		Vector4? rotation = null;
		int Offset( int part, int saved ) => saved < 0 ? -1 : sequential is null ? saved : sequential[track * 3 + part];

		int offset = Offset( 0, trackOffsets[track * 2] );
		if ( offset >= 0 ) position = PerTrackVector( offset, time );
		offset = Offset( 1, trackOffsets[track * 2 + 1] );
		if ( offset >= 0 ) rotation = PerTrackQuaternion( offset, time );
		if ( scaleOffsets.Length > 0 )
		{
			offset = Offset( 2, scaleOffsets[track * scaleStrip] );
			if ( offset >= 0 ) scale = PerTrackVector( offset, time );
		}
		return new Key( position, rotation, scale );
	}

	/// <summary>
	/// A track's header: its format, which components it keys, whether a frame table follows, how many
	/// keys it has, and the sizes of one key and of the bounds before the keys.
	/// </summary>
	(int Format, int Flags, int Count, int KeySize, int BoundsSize) Header( int offset, bool rotation )
	{
		int header = BinaryPrimitives.ReadInt32LittleEndian( stream.AsSpan( offset ) );
		int format = (header >> 28) & 15, flags = (header >> 24) & 15, count = header & 0xFFFFFF;
		int components = (flags & 1) + ((flags >> 1) & 1) + ((flags >> 2) & 1);
		// A track with no component marked keys all three.
		if ( components == 0 ) components = 3;
		int keySize = format switch
		{
			Raw => rotation ? 16 : components * 4,
			Float96 => components * 4,
			Fixed48 => components * 2,
			IntervalFixed32 or Fixed32 or Float32 => 4,
			_ => 0
		};
		return (format, flags, count, keySize, format == IntervalFixed32 ? components * 8 : 0);
	}

	int PerTrackSize( int offset, bool rotation )
	{
		var (_, flags, count, keySize, boundsSize) = Header( offset, rotation );
		int size = 4 + boundsSize + keySize * count;
		if ( (flags & 8) != 0 ) size = ((size + 3) & ~3) + count * (FrameCount > 255 ? 2 : 1);
		return (size + 3) & ~3;
	}

	Vector3 PerTrackVector( int offset, float time )
	{
		var (format, flags, count, keySize, boundsSize) = Header( offset, false );
		int keys = offset + 4 + boundsSize;
		var (first, second, blend) = Keys( keys + count * keySize, count, time, (flags & 8) != 0 );
		var a = ReadVector( keys + first * keySize, format, flags, offset + 4, perTrack: true );
		return first == second ? a : Vector3.Lerp( a, ReadVector( keys + second * keySize, format, flags, offset + 4, perTrack: true ), blend );
	}

	Vector4 PerTrackQuaternion( int offset, float time )
	{
		var (format, flags, count, keySize, boundsSize) = Header( offset, true );
		int keys = offset + 4 + boundsSize;
		var (first, second, blend) = Keys( keys + count * keySize, count, time, (flags & 8) != 0 );
		var a = ReadQuaternion( keys + first * keySize, format, flags, offset + 4 );
		return first == second ? a : Blend( a, ReadQuaternion( keys + second * keySize, format, flags, offset + 4 ), blend );
	}

	float Float( int offset ) => BinaryPrimitives.ReadSingleLittleEndian( stream.AsSpan( offset ) );
	int Short( int offset ) => BinaryPrimitives.ReadUInt16LittleEndian( stream.AsSpan( offset ) );
	uint Packed( int offset ) => BinaryPrimitives.ReadUInt32LittleEndian( stream.AsSpan( offset ) );

	/// <summary>
	/// The least value and the span of each keyed component, saved before a track's keys.
	/// </summary>
	(Vector3 Least, Vector3 Span) Bounds( int offset, int flags, bool perTrack )
	{
		if ( !perTrack ) return (new Vector3( Float( offset ), Float( offset + 4 ), Float( offset + 8 ) ), new Vector3( Float( offset + 12 ), Float( offset + 16 ), Float( offset + 20 ) ));
		Vector3 least = default, span = default;
		for ( int axis = 0; axis < 3; axis++ )
		{
			if ( (flags & (1 << axis)) == 0 ) continue;
			least[axis] = Float( offset );
			span[axis] = Float( offset + 4 );
			offset += 8;
		}
		return (least, span);
	}

	Vector3 ReadVector( int offset, int format, int flags, int bounds, bool perTrack = false )
	{
		if ( (flags & 7) == 0 ) flags |= 7;
		var value = new Vector3();
		switch ( format )
		{
			case Raw or Float96:
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (flags & (1 << axis)) == 0 ) continue;
					value[axis] = Float( offset );
					offset += 4;
				}
				break;
			case Fixed48:
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (flags & (1 << axis)) == 0 ) continue;
					value[axis] = (Short( offset ) - 32767) / 255f;
					offset += 2;
				}
				break;
			case IntervalFixed32:
				// Ten bits of X, then eleven each of Y and Z.
				uint packed = Packed( offset );
				var (least, span) = Bounds( bounds, flags, perTrack );
				value = new Vector3( ((int)(packed & 1023) - 511) / 511f, ((int)((packed >> 10) & 2047) - 1023) / 1023f, ((int)(packed >> 21) - 1023) / 1023f ) * span + least;
				break;
		}
		return value;
	}

	Vector4 ReadQuaternion( int offset, int format, int flags, int bounds )
	{
		if ( (flags & 7) == 0 ) flags |= 7;
		var value = new Vector3();
		switch ( format )
		{
			case Raw:
				return new Vector4( Float( offset ), Float( offset + 4 ), Float( offset + 8 ), Float( offset + 12 ) );
			case Float96:
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (flags & (1 << axis)) == 0 ) continue;
					value[axis] = Float( offset );
					offset += 4;
				}
				break;
			case Fixed48:
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (flags & (1 << axis)) == 0 ) continue;
					value[axis] = (Short( offset ) - 32767) / 32767f;
					offset += 2;
				}
				break;
			case IntervalFixed32 or Fixed32:
				// Eleven bits each of X and Y, then ten of Z.
				uint packed = Packed( offset );
				value = new Vector3( ((int)(packed >> 21) - 1023) / 1023f, ((int)((packed >> 10) & 2047) - 1023) / 1023f, ((int)(packed & 1023) - 511) / 511f );
				if ( format == IntervalFixed32 )
				{
					var (least, span) = Bounds( bounds, flags, KeyFormat == PerTrack );
					value = value * span + least;
				}
				break;
			case Float32:
				uint small = Packed( offset );
				value = new Vector3( SmallFloat( small >> 21, 7 ), SmallFloat( (small >> 10) & 2047, 7 ), SmallFloat( small & 1023, 6 ) );
				break;
			default:
				return new Vector4( 0, 0, 0, 1 );
		}

		// W is left out: the quaternion is saved with it positive.
		float w = 1 - value.LengthSquared;
		return new Vector4( value.x, value.y, value.z, w > 0 ? MathF.Sqrt( w ) : 0 );
	}

	/// <summary>
	/// A float of a sign bit, three bits of exponent and a few of mantissa.
	/// </summary>
	static float SmallFloat( uint bits, int mantissaBits )
	{
		if ( bits == 0 ) return 0;
		uint mantissa = bits & ((1u << mantissaBits) - 1);
		int exponent = (int)((bits >> mantissaBits) & 7) - 3;
		float value = (1 + mantissa / (float)(1 << mantissaBits)) * MathF.Pow( 2, exponent );
		return ((bits >> (mantissaBits + 3)) & 1) != 0 ? -value : value;
	}

	/// <summary>
	/// Part of the way from one rotation to another, the short way round.
	/// </summary>
	static Vector4 Blend( Vector4 a, Vector4 b, float amount )
	{
		if ( Vector4.Dot( a, b ) < 0 ) b = -b;
		var blended = a + (b - a) * amount;
		float length = blended.Length;
		return length > 0 ? blended / length : a;
	}
}
