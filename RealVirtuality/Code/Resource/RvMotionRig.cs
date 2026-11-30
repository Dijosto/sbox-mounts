using Sandbox.Animation;
using Vec3 = System.Numerics.Vector3;
using Quat = System.Numerics.Quaternion;

namespace RealVirtuality;

/// <summary>
/// Builds clips on demand against the same rest pivots used to skin the mounted model.
/// </summary>
internal sealed class RvMotionRig
{
	internal Skeleton Skeleton { get; }
	readonly string[] names;
	readonly Vec3[] pivots;
	readonly Vec3[] parents;
	readonly int[] parentIndices;
	readonly bool[] followsHead;
	readonly IReadOnlyDictionary<string, string> originalHierarchy;

	internal RvMotionRig( string path, OdolModel model, IReadOnlyDictionary<string, Vec3> sourcePivots, IReadOnlyDictionary<string, string> authoredParents )
	{
		names = model.BoneNames;
		if ( names.Where( ( name, i ) => authoredParents[name] != model.BoneParents[i] ).Any() )
			originalHierarchy = authoredParents;
		pivots = new Vec3[names.Length];
		parents = new Vec3[names.Length];
		parentIndices = new int[names.Length];
		followsHead = new bool[names.Length];
		var builder = new SkeletonBuilder();
		var byName = new Dictionary<string, Vec3>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < names.Length; i++ )
		{
			string parent = model.BoneParents[i];
			// Body RTMs contain compensating tracks for the separate facial rig.
			// The mounted head already has its neutral expression baked into the mesh.
			int ancestor = Array.FindIndex( names, 0, i, name => name.Equals( parent, StringComparison.OrdinalIgnoreCase ) );
			parentIndices[i] = ancestor;
			followsHead[i] = sourcePivots.ContainsKey( "pelvis" ) && (parent == "head" || (ancestor >= 0 && followsHead[ancestor]));
			parents[i] = byName.GetValueOrDefault( parent, model.ModelCenter );
			pivots[i] = byName[names[i]] = sourcePivots.GetValueOrDefault( names[i], parents[i] );
			builder.AddBone( names[i], new Transform( RvUtility.EnginePoint( pivots[i] - parents[i] ) ),
				ancestor >= 0 ? names[ancestor] : string.IsNullOrEmpty( parent ) ? null : parent );
		}
		Skeleton = builder.Create( path );
	}

	internal Clip Build( string path, RvMotion motion, float speed )
	{
		if ( originalHierarchy is not null && !motion.Absolute )
			motion.MakeAbsolute( originalHierarchy );
		var keys = motion.Phases;
		int frames = keys.Length;
		// CfgMoves defines positive speed in cycles/second and negative speed as seconds/cycle.
		float fps = speed > 0 ? speed * (frames - 1) : speed < 0 ? (frames - 1) / -speed : 30;
		var clip = new ClipBuilder { Skeleton = Skeleton, FrameRate = frames == 1 || !float.IsFinite( fps ) ? 30 : fps };
		var source = names.Select( name => Array.FindIndex( motion.Bones, b => string.Equals( b, name, StringComparison.OrdinalIgnoreCase ) ) ).ToArray();
		for ( int i = 0; i < names.Length; i++ )
			if ( followsHead[i] )
				source[i] = -1;
		var ancestors = new int[names.Length];
		for ( int i = 0; i < names.Length; i++ )
		{
			int parent = parentIndices[i];
			while ( parent >= 0 && source[parent] < 0 )
				parent = parentIndices[parent];
			ancestors[i] = parent < 0 ? -1 : source[parent];
		}
		var transforms = new Transform[names.Length];
		int lo = 0;
		for ( int frame = 0; frame < frames; frame++ )
		{
			float phase = frames == 1 ? 0 : frame / (float)(frames - 1);
			while ( lo + 1 < frames && keys[lo + 1] <= phase )
				lo++;
			int hi = Math.Min( lo + 1, frames - 1 );
			float t = keys[hi] > keys[lo] ? Math.Clamp( (phase - keys[lo]) / (keys[hi] - keys[lo]), 0, 1 ) : 0;
			for ( int i = 0; i < names.Length; i++ )
			{
				int j = source[i];
				var a = motion.LocalPose( lo, j, ancestors[i] );
				var b = motion.LocalPose( hi, j, ancestors[i] );
				var q = Quat.Slerp( a.Rotation, b.Rotation, t );
				var point = Vec3.Transform( pivots[i], q ) + Vec3.Lerp( a.Offset, b.Offset, t ) - parents[i];
				transforms[i] = new( RvUtility.EnginePoint( point ), new Rotation( -q.Z, q.X, -q.Y, q.W ) );
			}
			clip.AddFrame( transforms, new Transform( RvUtility.EnginePoint( motion.TotalMotion * phase ) ) );
		}
		return clip.Create( path );
	}
}
