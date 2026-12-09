using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Unity.Formats;

/// <summary>
/// An animation clip, sampled at its own frame rate. A clip moves objects it knows only by a checksum of their
/// path below the object that plays it.
/// </summary>
internal sealed class UnityAnimation
{
	public enum Property
	{
		Position,
		Rotation,
		Scale,
		Euler,

		/// <summary>Whether the object is switched on: one value, on from a half up.</summary>
		Active,

		/// <summary>Whether the object's own renderer draws (not its children): one value, on from a half up.</summary>
		Enabled
	}

	/// <summary>Whether a track switches something on and off rather than moving it.</summary>
	public static bool Switches( Property property ) => property is Property.Active or Property.Enabled;

	/// <summary>
	/// What one object's property does over the clip. Its values start at <see cref="Curve"/> in each frame.
	/// </summary>
	public readonly record struct Track( uint Path, Property Property, int RotationOrder, int Curve );

	public string Name;
	public float FrameRate;
	public bool Loops;
	public int FrameCount;
	public int CurveCount;
	public Track[] Tracks;

	/// <summary>
	/// Every curve's value at every frame, a frame after another.
	/// </summary>
	public float[] Samples;

	public ReadOnlySpan<float> Frame( int frame ) => Samples.AsSpan( frame * CurveCount, CurveCount );

	/// <summary>
	/// A function the clip calls on its object's scripts when it reaches a frame, with the text given it.
	/// </summary>
	public readonly record struct Event( int Frame, string Function, string Data );

	public Event[] Events = [];

	const int TransformClass = 4, GameObjectClass = 1;

	// The renderers a clip may switch: any renderer, a mesh's, a skinned mesh's, a sprite's.
	static readonly int[] RendererClasses = [25, 23, 137, 212];

	// A property other than a transform's is known by the checksum of its name.
	static readonly uint ActiveAttribute = PathHash( "m_IsActive" ), EnabledAttribute = PathHash( "m_Enabled" );

	public static UnityAnimation Read( UnityAsset asset )
	{
		var data = asset.Read();
		var muscle = data.Struct( "m_MuscleClip" );
		var clip = muscle?.Struct( "m_Clip" )?.Struct( "data" ) ?? throw new NotSupportedException( "Only clips built for an animator are supported." );
		var streamed = clip.Struct( "m_StreamedClip" );
		var dense = clip.Struct( "m_DenseClip" );
		var constant = clip.Struct( "m_ConstantClip" ).Array<float>( "data" );

		// Curves are numbered through the three ways a clip stores them, in this order.
		int streamedCount = streamed.Int( "curveCount" ), denseCount = dense.Int( "m_CurveCount" );
		var animation = new UnityAnimation
		{
			Name = data.String( "m_Name" ),
			FrameRate = Math.Max( data.Float( "m_SampleRate" ), 1 ),
			Loops = muscle.Bool( "m_LoopTime" ),
			CurveCount = streamedCount + denseCount + constant.Length
		};

		// Each binding takes as many curves as its property has parts.
		var tracks = new List<Track>();
		int curve = 0;
		foreach ( UnityStruct binding in data.Struct( "m_ClipBindingConstant" ).Array( "genericBindings" ) )
		{
			uint attribute = (uint)binding.Long( "attribute" );
			bool transform = binding.Int( "typeID" ) == TransformClass && attribute is >= 1 and <= 4;
			int size = !transform ? 1 : attribute == 2 ? 4 : 3;
			if ( transform && curve + size <= animation.CurveCount )
				tracks.Add( new( (uint)binding.Long( "path" ), (Property)(attribute - 1), binding.Int( "customType" ), curve ) );
			else if ( binding.Int( "typeID" ) == GameObjectClass && attribute == ActiveAttribute && curve < animation.CurveCount )
				tracks.Add( new( (uint)binding.Long( "path" ), Property.Active, 0, curve ) );
			else if ( Array.IndexOf( RendererClasses, binding.Int( "typeID" ) ) >= 0 && attribute == EnabledAttribute && curve < animation.CurveCount )
				tracks.Add( new( (uint)binding.Long( "path" ), Property.Enabled, 0, curve ) );
			curve += size;
		}
		animation.Tracks = [.. tracks];

		float start = muscle.Float( "m_StartTime" ), stop = muscle.Float( "m_StopTime" );
		animation.FrameCount = Math.Max( (int)MathF.Round( (stop - start) * animation.FrameRate ) + 1, 1 );

		var events = new List<Event>();
		foreach ( var item in data.Array( "m_Events" ) )
		{
			if ( item is not UnityStruct called ) continue;
			int frame = Math.Clamp( (int)MathF.Round( (called.Float( "time" ) - start) * animation.FrameRate ), 0, animation.FrameCount - 1 );
			events.Add( new( frame, called.String( "functionName" ), called.String( "data" ) ) );
		}
		events.Sort( ( a, b ) => a.Frame.CompareTo( b.Frame ) );
		animation.Events = [.. events];
		animation.Samples = new float[animation.FrameCount * animation.CurveCount];

		SampleStreamed( animation, streamed.Array<uint>( "data" ), streamedCount, start );
		SampleDense( animation, dense, streamedCount, start );
		for ( int frame = 0; frame < animation.FrameCount; frame++ )
			constant.CopyTo( animation.Samples.AsSpan( frame * animation.CurveCount + streamedCount + denseCount ) );
		return animation;
	}

	/// <summary>
	/// Streamed curves are keys in time order, each a cubic that holds until its curve's next key.
	/// </summary>
	static void SampleStreamed( UnityAnimation animation, uint[] words, int curveCount, float start )
	{
		if ( curveCount == 0 || words.Length == 0 ) return;
		var data = new byte[words.Length * 4];
		Buffer.BlockCopy( words, 0, data, 0, data.Length );

		var times = new float[curveCount];
		var cubics = new float[curveCount * 4];
		int offset = 0;
		for ( int frame = 0; frame < animation.FrameCount; frame++ )
		{
			float time = start + frame / animation.FrameRate;
			while ( offset + 8 <= data.Length )
			{
				float keyTime = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset ) );
				// Allow for the rounding of the frame's time.
				if ( keyTime > time + 1e-5f ) break;
				int keys = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset + 4 ) );
				offset += 8;
				for ( int key = 0; key < keys && offset + 20 <= data.Length; key++, offset += 20 )
				{
					int index = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset ) );
					if ( (uint)index >= (uint)curveCount ) continue;
					times[index] = keyTime;
					for ( int i = 0; i < 4; i++ ) cubics[index * 4 + i] = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset + 4 + i * 4 ) );
				}
			}

			var output = animation.Samples.AsSpan( frame * animation.CurveCount, curveCount );
			for ( int index = 0; index < curveCount; index++ )
			{
				// The first keys are stamped long before the clip starts, and hold their value.
				float elapsed = times[index] < start ? 0 : Math.Max( time - times[index], 0 );
				var cubic = cubics.AsSpan( index * 4, 4 );
				output[index] = ((cubic[0] * elapsed + cubic[1]) * elapsed + cubic[2]) * elapsed + cubic[3];
			}
		}
	}

	/// <summary>
	/// Dense curves are plain samples at a rate of their own.
	/// </summary>
	static void SampleDense( UnityAnimation animation, UnityStruct dense, int firstCurve, float start )
	{
		int curveCount = dense.Int( "m_CurveCount" ), frameCount = dense.Int( "m_FrameCount" );
		var samples = dense.Array<float>( "m_SampleArray" );
		if ( curveCount == 0 || frameCount == 0 || samples.Length < curveCount * frameCount ) return;
		float rate = dense.Float( "m_SampleRate" ), begin = dense.Float( "m_BeginTime" );
		for ( int frame = 0; frame < animation.FrameCount; frame++ )
		{
			float at = Math.Clamp( (start + frame / animation.FrameRate - begin) * rate, 0, frameCount - 1 );
			int before = (int)at, after = Math.Min( before + 1, frameCount - 1 );
			float blend = at - before;
			var output = animation.Samples.AsSpan( frame * animation.CurveCount + firstCurve, curveCount );
			for ( int index = 0; index < curveCount; index++ )
				output[index] = samples[before * curveCount + index] * (1 - blend) + samples[after * curveCount + index] * blend;
		}
	}

	/// <summary>
	/// The checksum a clip knows an object by: CRC-32 of its path, names joined by slashes.
	/// </summary>
	public static uint PathHash( string path )
	{
		uint checksum = 0xFFFFFFFF;
		foreach ( byte value in Encoding.UTF8.GetBytes( path ) )
		{
			checksum ^= value;
			for ( int bit = 0; bit < 8; bit++ ) checksum = (checksum & 1) != 0 ? (checksum >> 1) ^ 0xEDB88320 : checksum >> 1;
		}
		return ~checksum;
	}
}
