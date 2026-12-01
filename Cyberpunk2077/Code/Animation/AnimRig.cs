using Cyberpunk2077.Red;
using System.Buffers.Binary;

namespace Cyberpunk2077;

/// <summary>
/// A skeleton (animRig, .rig): bone names, parents, and the reference pose with each bone local to its parent.
/// Transforms here and in <see cref="AnimClip"/> are in game space (meters, REDengine axes); convert them with
/// <see cref="RedSpace"/> when they reach the engine.
/// </summary>
/// <remarks>
/// The parents and pose follow the properties: an int16 parent index per bone (-1 for a root), then per bone a
/// translation, a rotation quaternion and a scale, each four floats (the translation's and scale's last unused).
/// Parents always come before their children. Scales are left out: they're one but for the odd leaf bone, clips
/// don't animate them, and engine bones have none.
/// </remarks>
internal sealed class AnimRig
{
	const int TransformSize = 48;

	readonly Dictionary<string, int> _indices;

	AnimRig( string[] names, int[] parents, Transform[] reference )
	{
		BoneNames = names;
		Parents = parents;
		Reference = reference;
		_indices = new Dictionary<string, int>( names.Length, StringComparer.Ordinal );
		for ( var i = 0; i < names.Length; i++ )
			_indices.TryAdd( names[i], i );
	}

	public IReadOnlyList<string> BoneNames { get; }

	public IReadOnlyList<int> Parents { get; }

	public IReadOnlyList<Transform> Reference { get; }

	public int Count => BoneNames.Count;

	public int IndexOf( string name ) => name is not null && _indices.TryGetValue( name, out var index ) ? index : -1;

	public static AnimRig Read( RedObject rig )
	{
		if ( rig?.Type != "animRig" ) throw new InvalidDataException( $"Expected an animRig, not {rig?.Type ?? "nothing"}." );

		var names = rig.Array( "boneNames" ).Select( n => n as string ?? "" ).ToArray();
		var data = rig.Get<byte[]>( Cr2wFile.NativeField ) ?? [];
		if ( data.Length < names.Length * (2 + TransformSize) )
			throw new InvalidDataException( $"Rig has {names.Length} bones but only {data.Length} bytes of bone data." );

		var parents = new int[names.Length];
		var reference = new Transform[names.Length];
		var span = data.AsSpan();
		var transforms = span[(names.Length * 2)..];

		for ( var i = 0; i < names.Length; i++ )
		{
			parents[i] = BinaryPrimitives.ReadInt16LittleEndian( span[(i * 2)..] );
			if ( parents[i] >= i ) throw new InvalidDataException( $"Rig bone {names[i]} comes before its parent." );

			var bone = transforms.Slice( i * TransformSize, TransformSize );
			reference[i] = new Transform(
				new Vector3( Float( bone, 0 ), Float( bone, 4 ), Float( bone, 8 ) ),
				new Rotation( Float( bone, 16 ), Float( bone, 20 ), Float( bone, 24 ), Float( bone, 28 ) ).Normal );
		}

		return new AnimRig( names, parents, reference );
	}

	/// <summary>
	/// This rig with the bones of <paramref name="other"/> it lacks, such as a deformation rig's helper joints, after
	/// its own and hanging from the same parents by name. Bones whose parent neither rig has are left out.
	/// </summary>
	public AnimRig WithBonesOf( AnimRig other )
	{
		var names = BoneNames.ToList();
		var parents = Parents.ToList();
		var reference = Reference.ToList();
		var indices = new Dictionary<string, int>( _indices, StringComparer.Ordinal );

		for ( var i = 0; i < other.Count; i++ )
		{
			var name = other.BoneNames[i];
			if ( indices.ContainsKey( name ) ) continue;

			var parent = other.Parents[i] < 0 ? -1 : indices.GetValueOrDefault( other.BoneNames[other.Parents[i]], -2 );
			if ( parent == -2 ) continue;

			indices[name] = names.Count;
			names.Add( name );
			parents.Add( parent );
			reference.Add( other.Reference[i] );
		}

		return new AnimRig( names.ToArray(), parents.ToArray(), reference.ToArray() );
	}

	/// <summary>
	/// A pose's bones relative to the rig's root, from their transforms local to each parent.
	/// </summary>
	public Transform[] ToModel( IReadOnlyList<Transform> local )
	{
		var model = new Transform[Count];
		for ( var i = 0; i < model.Length; i++ )
			model[i] = Parents[i] < 0 ? local[i] : model[Parents[i]].ToWorld( local[i] );

		return model;
	}

	static float Float( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadSingleLittleEndian( data[offset..] );
}
