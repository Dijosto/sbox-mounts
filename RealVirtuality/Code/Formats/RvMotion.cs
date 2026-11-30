using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Retail BMTR and RTM bind-space motion in ODOL coordinates.
/// </summary>
internal sealed class RvMotion
{
	internal readonly record struct Pose( Quaternion Rotation, Vec3 Offset )
	{
		internal Matrix4x4 Matrix
		{
			get
			{
				var m = Matrix4x4.CreateFromQuaternion( Rotation );
				m.Translation = Offset;
				return m;
			}
		}
	}

	internal string[] Bones { get; }
	internal float[] Phases { get; }
	internal Pose[][] Frames { get; }
	internal Vec3 TotalMotion { get; }
	internal bool Absolute { get; private set; }

	internal RvMotion( byte[] bytes, bool firstPoseOnly = false )
	{
		using var r = new BinaryReader( new MemoryStream( bytes ) );
		uint signature = r.ReadUInt32();
		if ( signature == 0x5f4d5452 && r.ReadUInt32() == 0x31303130 )
		{
			Absolute = true;
			TotalMotion = r.Triple();
			(Bones, Phases, Frames) = ReadAbsolute( r, firstPoseOnly );
			return;
		}
		int version = r.ReadInt32();
		if ( signature != 0x52544d42 || version is not (3 or 4 or 5) )
			throw new InvalidDataException( "Unsupported animation format." );
		r.ReadByte();
		TotalMotion = r.Triple();
		int frames = r.Count();
		r.Skip( 4 );
		int count = r.Count( 65536 );
		if ( r.Count() != count || frames == 0 )
			throw new InvalidDataException( "Invalid BMTR dimensions." );
		Bones = new string[count];
		for ( int i = 0; i < count; i++ )
			Bones[i] = r.CString();
		if ( version == 5 )
		{
			r.Skip( 4 );
			int properties = r.Count();
			for ( int i = 0; i < properties; i++ )
			{
				r.Skip( 4 );
				r.CString();
				r.ReadSingle();
				r.CString();
			}
		}
		if ( r.Count() != frames )
			throw new InvalidDataException( "Invalid BMTR phase count." );
		Phases = new float[frames];
		Buffer.BlockCopy( r.Block( checked(frames * 4), compressionFlag: version == 5 ), 0, Phases, 0, frames * 4 );
		Frames = new Pose[firstPoseOnly ? 1 : frames][];
		for ( int frame = 0; frame < Frames.Length; frame++ )
		{
			int transforms = r.Count( count );
			var poses = Frames[frame] = new Pose[transforms];
			if ( version == 5 && transforms == 0 )
				r.ReadBoolean();
			var block = r.Block( transforms * 14, compressionFlag: version == 5 );
			for ( int i = 0; i < transforms; i++ )
			{
				var f = block.AsSpan( i * 14, 14 );
				var q = new Quaternion( BinaryPrimitives.ReadInt16LittleEndian( f ), -BinaryPrimitives.ReadInt16LittleEndian( f[2..] ),
					BinaryPrimitives.ReadInt16LittleEndian( f[4..] ), BinaryPrimitives.ReadInt16LittleEndian( f[6..] ) );
				var offset = new Vec3( -(float)BinaryPrimitives.ReadHalfLittleEndian( f[8..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( f[10..] ),
					-(float)BinaryPrimitives.ReadHalfLittleEndian( f[12..] ) );
				poses[i] = new( q.LengthSquared() == 0 ? Quaternion.Identity : Quaternion.Normalize( q ), offset );
			}
		}
	}

	static (string[], float[], Pose[][]) ReadAbsolute( BinaryReader r, bool firstPoseOnly )
	{
		int frames = r.Count(), count = r.Count( 65536 );
		long expected = 32L * count + frames * (4L + 80L * count);
		if ( frames == 0 || expected != r.BaseStream.Length - r.BaseStream.Position )
			throw new InvalidDataException( "Invalid RTM dimensions." );
		static string Name( ReadOnlySpan<byte> bytes )
		{
			int end = bytes.IndexOf( (byte)0 );
			return Encoding.ASCII.GetString( end < 0 ? bytes : bytes[..end] );
		}
		var header = new byte[32 * count];
		r.BaseStream.ReadExactly( header );
		var names = new string[count];
		var indices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < count; i++ )
			if ( !indices.TryAdd( names[i] = Name( header.AsSpan( 32 * i, 32 ) ), i ) )
				throw new InvalidDataException( "Duplicate RTM bone." );
		int length = firstPoseOnly ? 1 : frames;
		var phases = new float[length];
		var poses = new Pose[length][];
		Span<byte> field = stackalloc byte[32];
		for ( int frame = 0; frame < length; frame++ )
		{
			phases[frame] = r.ReadSingle();
			var row = poses[frame] = new Pose[count];
			for ( int i = 0; i < count; i++ )
			{
				// Frames usually list bones in header order, so only decode a name that differs.
				r.BaseStream.ReadExactly( field );
				int index = field.SequenceEqual( header.AsSpan( 32 * i, 32 ) ) ? i : indices.GetValueOrDefault( Name( field ), -1 );
				if ( index < 0 || row[index].Rotation != default )
					throw new InvalidDataException( "Invalid RTM frame bone." );
				var x = r.Triple();
				var y = r.Triple();
				var z = r.Triple();
				var matrix = new Matrix4x4( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1 );
				row[index] = new( Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( matrix ) ), r.Triple() );
			}
		}
		return (names, phases, poses);
	}

	internal Pose LocalPose( int frame, int bone, int parent )
	{
		var row = Frames[frame];
		if ( (uint)bone >= row.Length )
			return new( Quaternion.Identity, Vec3.Zero );
		var pose = row[bone];
		if ( !Absolute || (uint)parent >= row.Length )
			return pose;
		var inverse = Quaternion.Conjugate( row[parent].Rotation );
		return new( inverse * pose.Rotation, Vec3.Transform( pose.Offset - row[parent].Offset, inverse ) );
	}

	// BMTR tracks use the hierarchy in the asset, which can differ from the connected ragdoll rig.
	internal void MakeAbsolute( IReadOnlyDictionary<string, string> hierarchy )
	{
		if ( Absolute )
			return;
		var indices = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < Bones.Length; i++ )
			indices[Bones[i]] = i;
		var ordered = new List<(int Bone, int Parent)>();
		var visited = new bool[Bones.Length];
		void Visit( int bone )
		{
			if ( visited[bone] )
				return;
			visited[bone] = true;
			string name = Bones[bone].ToLowerInvariant();
			// An acyclic chain has at most one step per entry; a cycle through untracked bones would never end.
			for ( int steps = 0; steps < hierarchy.Count && hierarchy.TryGetValue( name, out name ) && name.Length > 0; steps++ )
			{
				if ( !indices.TryGetValue( name, out int parent ) || parent == bone )
					continue;
				Visit( parent );
				ordered.Add( (bone, parent) );
				break;
			}
		}
		for ( int i = 0; i < Bones.Length; i++ )
			Visit( i );
		foreach ( var row in Frames )
			foreach ( var (bone, parent) in ordered )
			{
				if ( bone >= row.Length || parent >= row.Length )
					continue;
				var p = row[parent];
				var b = row[bone];
				row[bone] = new( p.Rotation * b.Rotation, Vec3.Transform( b.Offset, p.Rotation ) + p.Offset );
			}
		Absolute = true;
	}
}
