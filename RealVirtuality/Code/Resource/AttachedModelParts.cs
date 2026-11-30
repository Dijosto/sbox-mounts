using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Resolves the proxies that are a fixed part of a model, such as a building's furniture,
/// into meshes in the parent's space. Proxies nest, so each part is searched for its own.
/// </summary>
internal sealed class AttachedModelParts( RvGameMount mount )
{
	readonly Dictionary<string, OdolModel> models = [];
	readonly Dictionary<(string, int), OdolModel.MeshData> lods = [];
	readonly HashSet<string> ancestors = [];

	/// <summary>
	/// The fixed parts of a level, at the level of each part that best matches <paramref name="resolution"/>.
	/// </summary>
	public IEnumerable<OdolModel.MeshData> Parts( OdolModel.MeshData parent, float resolution, string parentPath = null ) =>
		Parts( parent, resolution, Matrix4x4.Identity, parentPath );

	/// <summary>
	/// Parts the game's profile names stay on the model even when they hang from one of its bones.
	/// </summary>
	bool IsProfilePart( string path )
	{
		string file = path[(path.LastIndexOf( '/' ) + 1)..];
		foreach ( var prefix in mount.Profile.PlaceholderProxies )
		{
			if ( file.StartsWith( prefix, StringComparison.Ordinal ) )
				return false;
		}

		foreach ( var folder in mount.Profile.FixedProxyFolders )
		{
			if ( path.StartsWith( folder, StringComparison.Ordinal ) )
				return true;
		}

		return false;
	}

	bool IsFixedPart( string path )
	{
		var profile = mount.Profile;
		if ( profile.FixedPartModels.Contains( path ) )
			return true;

		foreach ( var folder in profile.FixedPartFolders )
		{
			if ( path.StartsWith( folder, StringComparison.Ordinal ) )
				return true;
		}

		foreach ( var folder in profile.InteriorProxyFolders )
		{
			if ( path.StartsWith( folder, StringComparison.Ordinal )
				&& (path.EndsWith( "_proxy", StringComparison.Ordinal ) || path.EndsWith( "/turnout_interier", StringComparison.Ordinal )) )
				return true;
		}

		return false;
	}

	OdolModel FindModel( string path )
	{
		if ( !models.TryGetValue( path, out var model ) )
		{
			var asset = mount.Find( path + ".p3d" );
			models[path] = model = asset is null ? null : new OdolModel( asset.OpenRead );
		}

		return model;
	}

	/// <summary>
	/// The part's level with the same purpose as the parent's, or its closest visual level.
	/// </summary>
	static int MatchLod( OdolModel model, float resolution )
	{
		int index = model.FindLod( resolution );
		if ( index >= 0 || resolution > LodResolution.CargoView )
			return index;

		float target = LodResolution.IsVisual( resolution ) ? resolution : 0;
		return model.VisualLods.OrderBy( i => Math.Abs( model.Resolutions[i] - target ) ).FirstOrDefault( -1 );
	}

	IEnumerable<OdolModel.MeshData> Parts( OdolModel.MeshData parent, float resolution, Matrix4x4 transform, string parentPath )
	{
		bool isRack = LodResolution.IsVisual( resolution ) && parentPath is not null && mount.Profile.WeaponRacks.Contains( parentPath );

		foreach ( var proxy in parent.Proxies )
		{
			bool displayed = isRack && mount.Profile.RackWeapons.Contains( proxy.Path );
			if ( !IsProfilePart( proxy.Path ) && (proxy.Bone >= 0 || (!displayed && !IsFixedPart( proxy.Path ))) )
				continue;

			// A part can't contain itself.
			if ( !ancestors.Add( proxy.Path ) )
				continue;

			try
			{
				var model = FindModel( proxy.Path );
				if ( model is null )
					continue;

				int index = MatchLod( model, resolution );
				if ( index < 0 )
					continue;

				if ( !lods.TryGetValue( (proxy.Path, index), out var part ) )
					lods[(proxy.Path, index)] = part = LodResolution.IsVisual( model.Resolutions[index] ) ? model.ReadVisualLod( index ) : model.ReadLod( index );

				var origin = proxy.Origin + proxy.Direction( model.ModelCenter );
				var matrix = new Matrix4x4(
					proxy.Right.X, proxy.Right.Y, proxy.Right.Z, 0,
					proxy.Up.X, proxy.Up.Y, proxy.Up.Z, 0,
					proxy.Forward.X, proxy.Forward.Y, proxy.Forward.Z, 0,
					origin.X, origin.Y, origin.Z, 1 ) * transform;

				if ( !Matrix4x4.Invert( matrix, out var inverse ) )
					continue;

				var normalMatrix = Matrix4x4.Transpose( inverse );
				var indices = part.Indices;
				if ( matrix.GetDeterminant() < 0 )
				{
					// A mirrored proxy flips the winding of its triangles.
					indices = indices.ToArray();
					RvUtility.ReverseTriangles( indices );
				}

				yield return part with
				{
					Positions = part.Positions.Select( v => Vec3.Transform( v, matrix ) ).ToArray(),
					Normals = part.Normals.Select( v => Vec3.Normalize( Vec3.TransformNormal( v, normalMatrix ) ) ).ToArray(),
					Indices = indices
				};

				foreach ( var child in Parts( part, model.Resolutions[index], matrix, proxy.Path + ".p3d" ) )
					yield return child;
			}
			finally
			{
				ancestors.Remove( proxy.Path );
			}
		}
	}
}
