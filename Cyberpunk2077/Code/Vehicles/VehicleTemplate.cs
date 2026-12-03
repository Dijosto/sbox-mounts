using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// A mesh of a vehicle appearance, placed in the vehicle's model space (game space). A rigid mesh follows
/// <see cref="Bone"/> (null: the body); a skinned one is bound to the deformation rig's bones.
/// </summary>
/// <param name="Appearance">The mesh appearance whose materials it's drawn with, or null for the mesh's first.</param>
/// <param name="ChunkMask">Which of the mesh's render chunks are drawn, by bit.</param>
internal sealed record VehicleMesh( string Name, RedResourceRef Mesh, string Appearance, ulong ChunkMask, Transform Placement, Vector3 Scale, string Bone, bool Skinned );

/// <summary>
/// A vehicle as its entity template (.ent) and one of its appearances (.app) put it together: the deformation rig its
/// moving parts hang from, the meshes, and where its lights and exhaust are. All in game space, the vehicle's origin
/// level with the wheels' centres.
/// </summary>
/// <remarks>
/// The components are in the templates' compiledData. Each hangs from what its parentTransform binds it to: a slot of
/// a slot component (which names a rig bone, the deformation_rig's), another component, or the rig's root, then its
/// own localTransform on top.
/// </remarks>
internal sealed class VehicleTemplate
{
	const string DeformationRig = "deformation_rig";

	readonly Dictionary<string, RedObject> _components = new( StringComparer.Ordinal );
	readonly Dictionary<string, (Transform Placement, string Bone)> _placed = new( StringComparer.Ordinal );

	public AnimRig Rig { get; }

	/// <summary>
	/// The rig's bones at rest, in model space.
	/// </summary>
	public Transform[] Rest { get; }

	public IReadOnlyList<VehicleMesh> Meshes { get; }

	/// <summary>
	/// The appearance's spot lights by component name, such as head_light_left_01.
	/// </summary>
	public IReadOnlyDictionary<string, Transform> SpotLights { get; }

	/// <summary>
	/// Where the exhaust's effects come out, if the vehicle has one.
	/// </summary>
	public Transform? Exhaust { get; }

	VehicleTemplate( GameMount mount, IEnumerable<RedObject> components )
	{
		foreach ( var component in components )
		{
			if ( component.String( "name" ) is { } name ) _components.TryAdd( name, component );
		}

		var rig = _components.GetValueOrDefault( DeformationRig )?.Ref( "rig" ) ?? throw new InvalidDataException( "The vehicle has no deformation rig." );
		Rig = AnimRig.Read( mount.OpenResource( rig ) ?? throw new FileNotFoundException( $"Rig {rig} isn't in the archives." ) );
		Rest = Rig.ToModel( Rig.Reference.ToArray() );

		Meshes = components.Where( IsDrawnMesh ).Select( c =>
		{
			var (placement, bone) = Place( c );
			return new VehicleMesh( c.String( "name" ) ?? "", c.Ref( "mesh" ), c.String( "meshAppearance" ),
				c.Has( "chunkMask" ) ? (ulong)c.Integer( "chunkMask" ) : ulong.MaxValue, placement, c.Vector( "visualScale", Vector3.One ), bone,
				c.Object( "skinning" )?.String( "bindName" ) == DeformationRig );
		} ).ToList();

		SpotLights = components.Where( c => c.Type == "vehicleLightComponent" && c.String( "type" ) == "LT_Spot" && c.String( "name" ) is not null )
			.GroupBy( c => c.String( "name" ) )
			.ToDictionary( g => g.Key, g => Place( g.First() ).Placement );

		Exhaust = Slot( _components.Values.FirstOrDefault( c => c.Type == "entSlotComponent" && c.Objects( "slots" ).Any( s => s.String( "slotName" ) == "fx_exhaust" ) ), "fx_exhaust" )?.Placement;
	}

	/// <param name="appearance">The entity's appearance name, or null for its first.</param>
	public static VehicleTemplate Read( GameMount mount, string entity, string appearance )
	{
		var template = mount.OpenResource( RedResourceRef.FromPath( entity ) ) ?? throw new FileNotFoundException( $"{entity} isn't in the archives." );
		var entry = template.Objects( "appearances" ).FirstOrDefault( a => appearance is null || a.String( "name" ) == appearance || a.String( "appearanceName" ) == appearance )
			?? throw new InvalidDataException( $"{entity} has no appearance {appearance}." );

		var resource = entry.Ref( "appearanceResource" );
		var definitions = mount.OpenResource( resource ) ?? throw new FileNotFoundException( $"{resource} isn't in the archives." );
		var definition = definitions.Objects( "appearances" ).FirstOrDefault( a => a.String( "name" ) == entry.String( "appearanceName" ) )
			?? throw new InvalidDataException( $"{resource} has no appearance {entry.String( "appearanceName" )}." );

		return new VehicleTemplate( mount, Components( template ).Concat( Components( definition ) ) );
	}

	static IEnumerable<RedObject> Components( RedObject holder ) =>
		holder.Buffer( "compiledData" ) is { } data ? RedPackage.Read( data.Data ) : [];

	/// <summary>
	/// A rig bone's place at rest, if the rig has it.
	/// </summary>
	public Transform? Bone( string name ) => Rig.IndexOf( name ) is >= 0 and var bone ? Rest[bone] : null;

	/// <summary>
	/// Meshes that are drawn up close: not the shadow proxies, which only cast the shadows the meshes themselves don't,
	/// nor the appearance proxy, the whole car in one low-detail mesh the game swaps in for all of them far away.
	/// </summary>
	static bool IsDrawnMesh( RedObject component ) =>
		component.Type.EndsWith( "MeshComponent", StringComparison.Ordinal )
		&& component.String( "LODMode" ) != "AppearanceProxy"
		&& component.Ref( "mesh" ) is { IsEmpty: false }
		&& component.Bool( "isEnabled", true )
		&& !(component.String( "name" )?.EndsWith( "_shadow", StringComparison.Ordinal ) ?? false);

	/// <summary>
	/// A component's place in model space, and the rig bone it moves with.
	/// </summary>
	(Transform Placement, string Bone) Place( RedObject component )
	{
		var name = component.String( "name" );
		if ( name is not null && _placed.TryGetValue( name, out var placed ) ) return placed;

		// Guards against binding cycles: a component being placed is at the origin to whatever binds to it
		if ( name is not null ) _placed[name] = (Transform.Zero, null);

		var parent = Parent( component.Object( "parentTransform" ) );
		var result = (parent.Placement.ToWorld( Local( component.Object( "localTransform" ) ) ), parent.Bone);
		if ( name is not null ) _placed[name] = result;
		return result;
	}

	(Transform Placement, string Bone) Parent( RedObject binding )
	{
		if ( binding?.String( "bindName" ) is not { } bindName || !_components.TryGetValue( bindName, out var target ) ) return (Transform.Zero, null);

		if ( target.Type == "entSlotComponent" && binding.String( "slotName" ) is { } slotName )
			return Slot( target, slotName ) ?? Place( target );

		// A rig's own transform is its root
		return target.Type == "entAnimatedComponent" ? (Transform.Zero, null) : Place( target );
	}

	/// <summary>
	/// A slot's place: on its bone, if it names one, of the slot component, offset by the slot's own transform.
	/// </summary>
	(Transform Placement, string Bone)? Slot( RedObject slots, string slotName )
	{
		var slot = slots?.Objects( "slots" ).FirstOrDefault( s => s.String( "slotName" ) == slotName );
		if ( slot is null ) return null;

		var (placement, bone) = Place( slots );
		if ( slot.String( "boneName" ) is { } boneName && Rig.IndexOf( boneName ) is >= 0 and var index )
			(placement, bone) = (placement.ToWorld( Rest[index] ), boneName);

		var offset = new Transform( slot.Vector( "relativePosition" ), Quaternion( slot.Object( "relativeRotation" ) ) );
		return (placement.ToWorld( offset ), bone);
	}

	/// <summary>
	/// A WorldTransform: a position in 15.17 fixed point and an orientation.
	/// </summary>
	static Transform Local( RedObject transform )
	{
		if ( transform is null ) return Transform.Zero;

		var position = transform.Object( "Position" );
		float Fixed( string axis ) => (position?.Object( axis )?.Integer( "Bits" ) ?? 0) / 131072f;
		return new Transform( new Vector3( Fixed( "x" ), Fixed( "y" ), Fixed( "z" ) ), Quaternion( transform.Object( "Orientation" ) ) );
	}

	static Rotation Quaternion( RedObject q ) => q is null
		? Rotation.Identity
		: new Rotation( q.Float( "i" ), q.Float( "j" ), q.Float( "k" ), q.Float( "r", 1 ) ).Normal;
}
