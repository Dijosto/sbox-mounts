using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// The game's resources for one weapon: its appearance (.app) and the clips the player's arms play with it (.anims).
/// </summary>
internal sealed record WeaponAssets( string Appearance, string ArmsClips );

/// <summary>
/// Builds weapon models from the game's rigs, meshes and clips: the first-person view model, the player's arms holding
/// the weapon with its clips baked into the <see cref="WeaponSequence"/>s, and the weapon alone.
/// </summary>
/// <remarks>
/// Everything goes on one <see cref="WeaponSkeleton"/>. The arms are the player skeleton, which the arm clips animate,
/// plus the helper joints of its deformation rig that the arms mesh is skinned to as well; the game drives those at
/// runtime, and here the forearms' and hands' are driven too (<see cref="DeformationGraph"/>) while the rest follow
/// their parents. The game's arm IK isn't reproduced either: the hands follow the clips' arm bones, not the IK targets
/// the game also animates. The view model's origin is the first-person camera, looking down +X; the weapon alone has
/// its grip at the origin, pointing down +X as it's held.
/// </remarks>
internal static class WeaponModelBuilder
{
	/// <summary>
	/// The attachment on the weapon's fx_muzzle bone that shots and flashes come from.
	/// </summary>
	public const string MuzzleAttachment = "muzzle";

	const string PlayerSkeleton = @"base\characters\entities\player\player_woman_skeleton.rig";
	const string ArmsDeformations = @"base\characters\entities\player\deformations_rigs_wa\player_woman_base_deformations.rig";
	const string ArmsDeformationGraph = @"base\characters\entities\player\deformations_rigs_wa\player_woman_base_deformations.animgraph";
	const string ArmsMesh = @"base\characters\common\player_base_bodies\player_female_average\arms_hq\a0_000_pwa_base_hq__full.mesh";

	/// <summary>
	/// Covers the arms and weapon around the camera through every clip; bind-pose bounds wouldn't.
	/// </summary>
	const float ViewBoundsSize = 4 * RedSpace.MetersToInches;

	public static Model BuildViewModel( GameMount mount, string name, WeaponAssets assets )
	{
		var arms = Arms( mount, assets.ArmsClips );
		var skeleton = new WeaponSkeleton( arms, Parts( mount, assets ), WeaponSkeleton.CameraOrigin( arms ), Deformations( mount, arms.Rig ) );
		var builder = Begin( mount, name, skeleton, BBox.FromPositionAndSize( 0, ViewBoundsSize ) );

		foreach ( var sequence in WeaponSequence.All )
		{
			if ( skeleton.Bake( arms, sequence ) is not { } baked ) continue;

			var animation = builder.AddAnimation( sequence.Name, baked.FrameRate ).WithLooping( sequence.Looping );
			foreach ( var frame in baked.Frames )
				animation.AddFrame( frame.AsSpan() );
		}

		return builder.Create();
	}

	public static Model BuildWorldModel( GameMount mount, string name, WeaponAssets assets )
	{
		var skeleton = new WeaponSkeleton( null, Parts( mount, assets ), WeaponSkeleton.HeldOrigin( Arms( mount, assets.ArmsClips ) ) );
		return Begin( mount, name, skeleton, null ).Create();
	}

	/// <summary>
	/// The sounds each view model sequence triggers, from its arm and part clips: Wwise event names by time.
	/// </summary>
	public static Dictionary<string, (float Time, string Event)[]> SequenceSounds( GameMount mount, WeaponAssets assets )
	{
		var sets = WeaponAppearance.Read( mount, assets.Appearance ).Where( p => p.Clips is not null ).Select( p => ReadClips( mount, p.Clips ) ).ToList();
		var arms = ReadClips( mount, RedResourceRef.FromPath( assets.ArmsClips ) );

		var sounds = new Dictionary<string, (float Time, string Event)[]>( StringComparer.Ordinal );
		foreach ( var sequence in WeaponSequence.All )
		{
			var events = arms.Sounds( sequence.Clip ).ToList();
			foreach ( var set in sets )
				events.AddRange( set.Sounds( sequence.PartClip ?? sequence.Clip ) );

			sounds[sequence.Name] = events.OrderBy( e => e.Time ).ToArray();
		}

		return sounds;
	}

	static WeaponRigPart Arms( GameMount mount, string clips )
	{
		var skeleton = ReadRig( mount, RedResourceRef.FromPath( PlayerSkeleton ) );
		var rig = skeleton.WithBonesOf( ReadRig( mount, RedResourceRef.FromPath( ArmsDeformations ) ) );
		var set = ReadClips( mount, RedResourceRef.FromPath( clips ) );
		var mesh = RedResourceRef.FromPath( ArmsMesh );
		var bones = MeshConverter.Open( mount, mesh )?.Array( "boneNames" ).OfType<string>().ToHashSet() ?? [];
		return new WeaponRigPart( null, rig, set, TryReadRig( mount, set.Rig ) ?? skeleton, [mesh], bones );
	}

	/// <summary>
	/// The constraints the game runs on the arms' helper joints, or null if they can't be read, which leaves the helpers
	/// following their parents.
	/// </summary>
	/// <remarks>
	/// Only the forearms and hands take them: that's what's in view, and where they reproduce the rig. The shoulders'
	/// and chest's orbit and spline setups don't yet, and would throw those joints out by centimeters.
	/// </remarks>
	static DeformationGraph Deformations( GameMount mount, AnimRig rig )
	{
		try
		{
			return mount.OpenResource( RedResourceRef.FromPath( ArmsDeformationGraph ) ) is { } graph
				? DeformationGraph.Read( graph, rig, new HashSet<string> { "LeftForeArm", "RightForeArm" } )
				: null;
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't read {ArmsDeformationGraph}" );
			return null;
		}
	}

	static List<WeaponRigPart> Parts( GameMount mount, WeaponAssets assets ) => WeaponAppearance.Read( mount, assets.Appearance ).Select( part =>
	{
		var set = part.Clips is null ? null : ReadClips( mount, part.Clips );
		return new WeaponRigPart( part.Name, ReadRig( mount, part.Rig ), set, TryReadRig( mount, set?.Rig ), part.Meshes );
	} ).ToList();

	/// <summary>
	/// A model builder with the skeleton's bones and meshes, posed at rest.
	/// </summary>
	static ModelBuilder Begin( GameMount mount, string name, WeaponSkeleton skeleton, BBox? viewBounds )
	{
		var reference = skeleton.Locals( p => p.Rig.Reference.ToArray() );
		var modelGame = skeleton.ToModel( reference );
		var modelEngine = skeleton.ToModel( reference.Select( RedSpace.ToEngine ).ToArray() );

		var builder = Model.Builder.WithName( name );
		builder.AddBones( skeleton.Bones.Select( ( _, i ) => new ModelBuilder.Bone(
			skeleton.Name( i ), skeleton.Parents[i] >= 0 ? skeleton.Name( skeleton.Parents[i] ) : null, modelEngine[i].Position, modelEngine[i].Rotation ) ).ToArray() );

		if ( Enumerable.Range( 0, skeleton.Bones.Count ).Select( skeleton.Name ).FirstOrDefault( n => n.EndsWith( "/fx_muzzle", StringComparison.Ordinal ) ) is { } muzzle )
			builder.AddAttachment( MuzzleAttachment, Vector3.Zero, Rotation.Identity, muzzle );

		var bounds = new List<BBox>();
		foreach ( var part in skeleton.Parts )
		{
			foreach ( var resource in part.Meshes )
			{
				foreach ( var (mesh, meshBounds) in BuildMeshes( mount, skeleton, part, resource, modelGame ) )
				{
					builder.AddMesh( mesh );
					bounds.Add( meshBounds );
				}
			}
		}

		builder.WithViewBounds( viewBounds ?? (bounds.Count > 0 ? BBox.FromBoxes( bounds ) : default) );
		return builder;
	}

	/// <summary>
	/// A mesh's most detailed chunks, skinned to the skeleton: its vertices are moved from the pose it was bound in to
	/// the skeleton's rest pose, and its bone influences renumbered to the skeleton's bones.
	/// </summary>
	static IEnumerable<(Mesh Mesh, BBox Bounds)> BuildMeshes( GameMount mount, WeaponSkeleton skeleton, WeaponRigPart part, RedResourceRef resource, Transform[] modelGame )
	{
		var mesh = MeshConverter.Open( mount, resource );
		if ( mesh is null )
		{
			Log.Warning( $"Weapon mesh {resource} isn't in the archives." );
			yield break;
		}

		var names = mesh.Array( "boneNames" ).Select( n => n as string ).ToArray();
		var inverseBinds = mesh.Objects( "boneRigMatrices" ).Select( RedMatrix.From ).ToArray();
		if ( names.Length == 0 || inverseBinds.Length != names.Length )
		{
			Log.Warning( $"Weapon mesh {resource} isn't skinned." );
			yield break;
		}

		var bones = names.Select( n => skeleton.IndexOf( part, part.Rig.IndexOf( n ) ) ).ToArray();
		if ( bones.Contains( -1 ) )
			Log.Warning( $"Weapon mesh {resource} is skinned to bones its part lacks: {string.Join( ", ", names.Where( ( _, i ) => bones[i] < 0 ) )}" );

		var root = skeleton.IndexOf( part, 0 );
		for ( var i = 0; i < bones.Length; i++ )
			if ( bones[i] < 0 ) bones[i] = root;

		var skin = bones.Select( ( b, i ) => inverseBinds[i].Then( RedMatrix.From( modelGame[b] ) ) ).ToArray();
		var description = MeshConverter.Prepare( mount, mesh, ResourcePath.ToMountPath( resource.Path ?? resource.ToString() ), skin, null, weights: true );

		foreach ( var chunk in description.Parts.Where( p => p.Lods == 0 || (p.Lods & 1) != 0 ) )
		{
			var vertices = new SkinnedVertex[chunk.Vertices.Length];
			for ( var v = 0; v < vertices.Length; v++ )
			{
				var (meshBones, weights) = (chunk.Weights[v].Bones, chunk.Weights[v].Weights);
				vertices[v] = new SkinnedVertex( chunk.Vertices[v], new Color32( Bone( meshBones.r ), Bone( meshBones.g ), Bone( meshBones.b ), Bone( meshBones.a ) ), weights );
			}

			var built = new Mesh( BuildMaterial( mount, description.Materials[chunk.MaterialSlot] ) );
			built.CreateVertexBuffer( vertices.Length, vertices );
			built.CreateIndexBuffer( chunk.Indices.Length, chunk.Indices );
			built.Bounds = chunk.Bounds;
			yield return (built, chunk.Bounds);
		}

		byte Bone( byte meshBone ) => (byte)(meshBone < bones.Length ? bones[meshBone] : root);
	}

	static Material BuildMaterial( GameMount mount, MeshConverter.MaterialSlot slot )
	{
		if ( slot?.Description is not { } description ) return MaterialConverter.Fallback;

		try
		{
			return mount.KeepMaterial( description );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build material {slot.Name}" );
			return MaterialConverter.Fallback;
		}
	}

	static AnimRig ReadRig( GameMount mount, RedResourceRef resource ) =>
		TryReadRig( mount, resource ) ?? throw new FileNotFoundException( $"Rig {resource} isn't in the archives." );

	static AnimRig TryReadRig( GameMount mount, RedResourceRef resource ) =>
		resource is null ? null : mount.OpenResource( resource ) is { } rig ? AnimRig.Read( rig ) : null;

	static AnimSet ReadClips( GameMount mount, RedResourceRef resource ) =>
		AnimSet.Read( mount.OpenResource( resource ) ?? throw new FileNotFoundException( $"Clips {resource} aren't in the archives." ) );
}
