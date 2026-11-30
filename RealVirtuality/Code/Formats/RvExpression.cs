using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// First pose of a retail Arma 2 BMTR expression, in ODOL model coordinates.
/// </summary>
internal sealed class RvExpression
{
	readonly Dictionary<string, Matrix4x4> bones = new( StringComparer.OrdinalIgnoreCase );
	readonly bool absoluteTracks;

	internal RvExpression( byte[] bytes )
	{
		var motion = new RvMotion( bytes, firstPoseOnly: true );
		absoluteTracks = motion.Absolute;
		for ( int i = 0; i < motion.Frames[0].Length; i++ )
			bones[motion.Bones[i]] = motion.Frames[0][i].Matrix;
	}

	internal void Apply( OdolModel model, OdolModel.MeshData mesh )
	{
		if ( mesh.Skin is null || model.BoneNames.Length == 0 )
			return;
		var absolute = new Matrix4x4[model.BoneNames.Length];
		for ( int i = 0; i < absolute.Length; ++i )
		{
			string parentName = model.BoneParents[i];
			int parent = Array.FindIndex( model.BoneNames, 0, i, name => name.Equals( parentName, StringComparison.OrdinalIgnoreCase ) );
			var inherited = parent >= 0 ? absolute[parent] : Matrix4x4.Identity;
			absolute[i] = bones.TryGetValue( model.BoneNames[i], out var pose )
				? (absoluteTracks ? pose : pose * inherited) : inherited;
		}
		for ( int i = 0; i < Math.Min( mesh.Positions.Length, mesh.Skin.Length ); ++i )
		{
			var (indices, weights) = mesh.Skin[i];
			var point = mesh.Positions[i] + model.ModelCenter;
			var position = Vec3.Zero;
			var normal = Vec3.Zero;
			float total = 0;
			for ( int j = 0; j < 32; j += 8 )
			{
				float weight = ((weights >> j) & 255) / 255f;
				uint bone = (indices >> j) & 255;
				if ( weight == 0 || bone >= absolute.Length )
					continue;
				var matrix = absolute[bone];
				position += weight * Vec3.Transform( point, matrix );
				normal += weight * Vec3.TransformNormal( mesh.Normals[i], matrix );
				total += weight;
			}
			// A vertex with no usable influence keeps its bind pose.
			if ( total == 0 )
				continue;
			mesh.Positions[i] = position - model.ModelCenter;
			if ( normal.LengthSquared() > 1e-12f )
				mesh.Normals[i] = Vec3.Normalize( normal );
		}
	}
}
