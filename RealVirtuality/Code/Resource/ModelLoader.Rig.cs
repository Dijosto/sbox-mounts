using Sandbox.ModelEditor.Nodes;
using Vec3 = System.Numerics.Vector3;

namespace RealVirtuality;

/// <summary>
/// Skeletons and ragdolls. P3D bones have names and parents but no rest pose, so pivots come
/// from elsewhere: a shared pivot model for humans, memory points and collision shapes for animals,
/// and the skin weights themselves in a game that ships no pivot model.
/// </summary>
internal sealed partial class ModelLoader
{
	const int MaxBones = 256;
	const string HumanRoot = "pelvis";

	/// <summary>
	/// The fixed bone added above a building's animated fragments.
	/// </summary>
	const string StructureRoot = "$structure";

	RvMotionRig motionRig;

	/// <summary>
	/// Clip loaders share one rig and can ask for it at the same time.
	/// </summary>
	readonly object motionRigLock = new();

	/// <summary>
	/// The skeleton child resources animate, built on the same pivots the mesh is skinned to.
	/// </summary>
	internal RvMotionRig GetMotionRig()
	{
		lock ( motionRigLock )
		{
			if ( motionRig is not null )
				return motionRig;

			var model = new OdolModel( asset.Read() );
			var authoredParents = ParentsByName( model );
			var pivots = RigPivots( model );
			if ( options.AnimatedStructure )
				authoredParents[StructureRoot] = "";

			return pivots is null ? null : motionRig = new( $"{Path}/character.skel", model, pivots, authoredParents );
		}
	}

	/// <summary>
	/// Each bone's parent by bone name. Names are matched without case, as RTMs and selections spell them freely.
	/// </summary>
	static Dictionary<string, string> ParentsByName( OdolModel model )
	{
		var parents = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < model.BoneNames.Length; i++ )
			parents.TryAdd( model.BoneNames[i], model.BoneParents[i] );

		return parents;
	}

	/// <summary>
	/// Bone pivots in model space, or null when the model can't be rigged.
	/// Reorders and reconnects the model's bones where that is needed to form a single tree.
	/// </summary>
	IReadOnlyDictionary<string, Vec3> RigPivots( OdolModel model )
	{
		if ( model.BoneNames.Length is 0 or > MaxBones )
			return null;

		if ( options.AnimatedStructure )
		{
			if ( model.BoneNames.Length >= MaxBones )
				return null;

			model.AddStructureRoot( StructureRoot );
			return new Dictionary<string, Vec3> { [model.BoneNames[0]] = model.ModelCenter };
		}

		bool animal = Host.Definitions.AnimalModels.Contains( modelPath )
			|| (Host.Profile.AnimalFolder is { } folder && modelPath.StartsWith( folder, StringComparison.OrdinalIgnoreCase ));

		if ( !animal && model.BoneNames.Contains( HumanRoot ) && model.BoneNames.Contains( "head" ) )
		{
			var human = Host.Profile.CharacterPivots is null ? SkinPivots( model ) : Host.CharacterPivots();
			return human.ContainsKey( HumanRoot ) ? human : null;
		}

		if ( !animal )
			return null;

		model.ConnectAnimalBones();
		if ( model.BoneParents.Count( string.IsNullOrEmpty ) != 1 )
			return null;

		var pivots = AnimalPivots( model );
		if ( Host.Profile.CharacterPivots is null )
			foreach ( var (bone, pivot) in SkinPivots( model ) )
				pivots[bone] = pivot;

		string root = RootBone( model );

		// Insect RTMs animate in model space and need no collision-derived pivots.
		if ( root == "body" && model.BoneNames.Contains( "ltwing" ) )
			pivots.TryAdd( root, model.ModelCenter );

		return pivots.ContainsKey( root ) ? pivots : null;
	}

	static string RootBone( OdolModel model ) => model.BoneNames[Array.FindIndex( model.BoneParents, string.IsNullOrEmpty )];

	/// <summary>
	/// The bone the ragdoll hangs from.
	/// </summary>
	static string BodyRoot( OdolModel model ) => model.BoneNames.Contains( HumanRoot ) ? HumanRoot : RootBone( model );

	static Dictionary<string, Vec3> AnimalPivots( OdolModel source )
	{
		var pivots = new Dictionary<string, Vec3>( StringComparer.OrdinalIgnoreCase );
		int geometry = source.FindLod( LodResolution.FireGeometry );
		if ( geometry < 0 )
			return pivots;

		// Animal rigs without a named memory pivot still have bone-local collision volumes.
		var selections = new Dictionary<string, int[]>();
		var mesh = source.ReadLod( geometry, boneSelections: selections );
		foreach ( var (bone, members) in selections )
		{
			var center = members.Aggregate( Vec3.Zero, ( sum, i ) => sum + mesh.Positions[i] ) / members.Length;
			pivots[bone] = center + source.ModelCenter;
		}

		foreach ( var (name, point) in source.ReadMemoryPoints() )
			pivots[name] = point;

		if ( selections.Count > 0 )
			pivots.TryAdd( source.BoneNames[0], source.ModelCenter );

		return pivots;
	}

	/// <summary>
	/// Estimates each joint from the finest mesh: a bone pivots where its vertices are shared with
	/// the nearest skinned ancestor. A bone that shares none, like the root, sits at the centre of its own.
	/// </summary>
	static Dictionary<string, Vec3> SkinPivots( OdolModel source )
	{
		var pivots = new Dictionary<string, Vec3>( StringComparer.OrdinalIgnoreCase );
		int lod = source.VisualLods.OrderBy( i => source.Resolutions[i] ).FirstOrDefault( -1 );
		if ( lod < 0 || source.ReadLod( lod, skinned: true ) is not { Skin: { } skin } mesh )
			return pivots;

		int bones = source.BoneNames.Length;
		var own = new (Vec3 Sum, float Weight)[bones];
		var shared = new Dictionary<(int Bone, int Other), (Vec3 Sum, float Weight)>();
		Span<int> index = stackalloc int[4];
		Span<float> weight = stackalloc float[4];

		for ( int vertex = 0; vertex < skin.Length; vertex++ )
		{
			var (packedBones, packedWeights) = skin[vertex];
			var position = mesh.Positions[vertex];
			int count = 0;

			for ( int slot = 0; slot < 32; slot += 8 )
			{
				float amount = ((packedWeights >> slot) & 255) / 255f;
				int bone = (int)((packedBones >> slot) & 255);
				if ( amount <= 0 || bone >= bones )
					continue;

				index[count] = bone;
				weight[count++] = amount;
				own[bone] = (own[bone].Sum + position * amount, own[bone].Weight + amount);
			}

			for ( int a = 0; a < count; a++ )
				for ( int b = 0; b < count; b++ )
				{
					if ( a == b )
						continue;

					float amount = MathF.Min( weight[a], weight[b] );
					var total = shared.GetValueOrDefault( (index[a], index[b]) );
					shared[(index[a], index[b])] = (total.Sum + position * amount, total.Weight + amount);
				}
		}

		for ( int bone = 0; bone < bones; bone++ )
		{
			if ( own[bone].Weight <= 0 )
				continue;

			var joint = own[bone];
			int ancestor = Parent( bone );
			for ( int depth = 0; ancestor >= 0 && own[ancestor].Weight <= 0 && depth < bones; depth++ )
				ancestor = Parent( ancestor );

			if ( ancestor >= 0 && shared.TryGetValue( (bone, ancestor), out var seam ) && seam.Weight > 0 )
				joint = seam;

			var pivot = joint.Sum / joint.Weight;

			// The root has no joint of its own, and its mesh can be lopsided. Centre it between the limbs that hang from it.
			if ( ancestor < 0 )
			{
				var seams = Enumerable.Range( 0, bones ).Where( child => Parent( child ) == bone && shared.ContainsKey( (bone, child) ) )
					.Select( child => shared[(bone, child)] ).Select( limb => limb.Sum / limb.Weight ).ToArray();
				if ( seams.Length > 1 )
					pivot = seams.Aggregate( Vec3.Zero, ( sum, point ) => sum + point ) / seams.Length;
			}

			pivots[source.BoneNames[bone]] = pivot + source.ModelCenter;
		}

		return pivots;

		int Parent( int bone ) => Array.FindIndex( source.BoneNames, name => name.Equals( source.BoneParents[bone], StringComparison.OrdinalIgnoreCase ) );
	}

	static void AddCharacterBones( ModelBuilder builder, OdolModel source, IReadOnlyDictionary<string, Vec3> pivots )
	{
		var origins = new Dictionary<string, Vec3>( StringComparer.OrdinalIgnoreCase );

		for ( int i = 0; i < source.BoneNames.Length; ++i )
		{
			string name = source.BoneNames[i], parent = source.BoneParents[i];
			var parentOrigin = origins.GetValueOrDefault( parent, source.ModelCenter );
			var origin = pivots.TryGetValue( name, out var pivot ) ? pivot : parentOrigin;

			// Runtime mesh creation takes the inverse of this transform as the mesh bind.
			// The engine derives the parent-relative joint transform when it assembles the skeleton.
			builder.AddBone( name, RvUtility.EnginePoint( origin - source.ModelCenter ), Rotation.Identity, parent );
			origins[name] = origin;
		}
	}

	/// <summary>
	/// One convex body of the ragdoll, in the space of the bone it follows.
	/// </summary>
	readonly record struct BodyPart( string Bone, Vector3 Pivot, Vector3[] Hull, float Volume, Surface Surface, Capsule? Link = null );

	/// <summary>
	/// The directions a hull is measured in to find its outermost points.
	/// </summary>
	static readonly Vector3[] HullDirections = Enumerable.Range( 0, 27 ).Where( i => i != 13 )
		.Select( i => new Vector3( i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1 ).Normal ).ToArray();

	/// <summary>
	/// The outermost points of a collision selection. A selection with too many points, or one made of
	/// several pieces, can leave its body with no shape at all.
	/// </summary>
	static Vector3[] HullPoints( Vector3[] points ) =>
		points.Length <= HullDirections.Length ? points
			: HullDirections.Select( direction => points.MaxBy( point => Vector3.Dot( point, direction ) ) ).Distinct().ToArray();

	/// <summary>
	/// Builds a ragdoll from the bone selections of the collision level: a hull per bone, joined
	/// to the nearest ancestor that also has one. Returns false when there aren't enough shapes.
	/// </summary>
	bool AddCharacterPhysics( ModelBuilder builder, OdolModel source, IReadOnlyDictionary<string, Vec3> pivots, string root )
	{
		int collisionLod = source.FindLod( Host.Profile.CharacterCollisionLod );
		if ( collisionLod < 0 )
			collisionLod = source.FindLod( LodResolution.FireGeometry );
		if ( collisionLod < 0 )
			return false;

		var selections = new Dictionary<string, int[]>( StringComparer.OrdinalIgnoreCase );
		var geometry = source.ReadLod( collisionLod, boneSelections: selections );

		// Some civilian rigs have a single spine2 torso. Bind the lowest authored
		// torso shape to the pelvis, the common ancestor of the spine and legs.
		string torso = new[] { root, "spine", "spine1", "spine2", "spine3" }.FirstOrDefault( selections.ContainsKey );
		if ( torso is null )
			return false;

		var parts = new List<BodyPart>();
		float totalVolume = 0;

		var parents = ParentsByName( source );
		string ParentOf( string bone ) => parents.GetValueOrDefault( bone ) ?? "";

		// Animals share the human rig's root name, so tell the two apart by the arms.
		bool human = source.BoneNames.Contains( "leftforearm", StringComparer.OrdinalIgnoreCase );

		// An animal's collision level leaves out its upper legs and tail. A bone between two that
		// have a shape is given a thin one of its own, so the limb doesn't stretch across the gap.
		bool Carries( string bone ) => source.BoneNames.Any( other =>
		{
			if ( other == bone || !selections.ContainsKey( other ) )
				return false;

			// Bounded, since a malformed hierarchy can loop.
			string up = ParentOf( other );
			for ( int depth = 0; up.Length > 0 && depth < source.BoneNames.Length; depth++, up = ParentOf( up ) )
				if ( up.Equals( bone, StringComparison.OrdinalIgnoreCase ) )
					return true;

			return false;
		} );

		foreach ( string bone in source.BoneNames )
		{
			if ( (bone == torso && bone != root) || !pivots.TryGetValue( bone, out var pivot ) )
				continue;
			if ( !selections.TryGetValue( bone == root ? torso : bone, out var members ) )
			{
				bool tail = bone.StartsWith( "tail", StringComparison.OrdinalIgnoreCase );
				if ( human || bone == root || !(tail || Carries( bone )) )
					continue;

				var start = RvUtility.EnginePoint( pivot - source.ModelCenter );
				string next = source.BoneNames.FirstOrDefault( child => ParentOf( child ).Equals( bone, StringComparison.OrdinalIgnoreCase ) && pivots.ContainsKey( child ) );
				Vector3 reach;
				if ( next is not null )
					reach = RvUtility.EnginePoint( pivots[next] - source.ModelCenter ) - start;
				else if ( tail && pivots.TryGetValue( ParentOf( bone ), out var before ) )
					reach = start - RvUtility.EnginePoint( before - source.ModelCenter );
				else
					continue;

				if ( reach.Length < 0.5f )
					continue;

				float thickness = Math.Clamp( reach.Length * 0.2f, 0.6f, 3 );
				parts.Add( new( bone, start, null, reach.Length * thickness * thickness * 4, Surface.FindByName( "flesh" ), new Capsule( Vector3.Zero, reach, thickness ) ) );
				totalVolume += parts[^1].Volume;
				continue;
			}

			var origin = RvUtility.EnginePoint( pivot - source.ModelCenter );
			var points = members.Select( vertex => RvUtility.EnginePoint( geometry.Positions[vertex] ) - origin ).ToArray();
			var size = BBox.FromPoints( points ).Size;
			float volume = size.x * size.y * size.z;
			if ( volume <= 0 )
				continue;

			var surface = Host.DominantImpactSurface( geometry, members.ToHashSet() ) ?? "flesh";
			parts.Add( new( bone, origin, points, volume, Surface.FindByName( surface ) ) );
			totalVolume += volume;
		}

		if ( parts.Count < 2 || parts[0].Bone != root )
			return false;

		var bodies = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

		// Zero has the engine weigh each body from its shape instead.
		float mass = float.IsFinite( source.Mass ) && source.Mass > 0 ? source.Mass : 0;

		foreach ( var part in parts )
		{
			int index = bodies.Count;
			bodies[part.Bone] = index;
			var body = builder.AddBody( mass * part.Volume / totalVolume, part.Surface, boneName: part.Bone )
				.SetBindPose( new Transform( part.Pivot ) );
			if ( part.Link is { } link )
				body.AddCapsule( link );
			else
				body.AddHull( HullPoints( part.Hull ) );

			if ( index == 0 )
				continue;

			string parent = ParentOf( part.Bone );
			for ( int depth = 0; parent.Length > 0 && !bodies.ContainsKey( parent ) && depth < source.BoneNames.Length; depth++ )
				parent = ParentOf( parent );

			int parentIndex = bodies.GetValueOrDefault( parent );
			var frame = new Transform( part.Pivot - parts[parentIndex].Pivot );

			if ( root == HumanRoot && TryAddLimbHinge( builder, source, pivots, part, parent, parentIndex, index, frame ) )
				continue;

			builder.AddBallJoint( parentIndex, index, frame, new Transform( Vector3.Zero ), false )
				.WithSwingLimit( 70 ).WithTwistLimit( -40, 40 );
		}

		return true;
	}

	/// <summary>
	/// Elbows and knees of the human rig bend on one axis.
	/// </summary>
	static bool TryAddLimbHinge( ModelBuilder builder, OdolModel source, IReadOnlyDictionary<string, Vec3> pivots,
		BodyPart part, string parent, int parentIndex, int index, Transform frame )
	{
		if ( part.Bone is "leftforearm" or "rightforearm" )
		{
			string side = part.Bone == "leftforearm" ? "left" : "right";
			if ( parent != side + "arm" || !pivots.TryGetValue( side + "hand", out var wrist ) )
				return false;

			// Use the slight flexion already present in the bind pose to orient
			// both hinges. Limits are relative to that pose, not a straight arm.
			var upper = frame.Position.Normal;
			var forearm = (RvUtility.EnginePoint( wrist - source.ModelCenter ) - part.Pivot).Normal;
			var axis = Vector3.Cross( upper, forearm );
			if ( axis.LengthSquared <= 0.0001f )
				return false;

			var rotation = Rotation.FromToRotation( Vector3.Up, axis.Normal );
			float flexion = Vector3.GetAngle( upper, forearm );
			builder.AddHingeJoint( parentIndex, index, frame.WithRotation( rotation ), new Transform( Vector3.Zero, rotation ) )
				.WithTwistLimit( -flexion, 140 - flexion );
			return true;
		}

		if ( part.Bone is "leftleg" or "rightleg"
			&& pivots.TryGetValue( "leftleg", out var leftKnee ) && pivots.TryGetValue( "rightleg", out var rightKnee )
			&& Vec3.DistanceSquared( leftKnee, rightKnee ) > 0 )
		{
			// The hinge rotates about local Z. The rig's right-to-left knee axis
			// gives positive flexion on both sides in the converted bind pose.
			var rotation = Rotation.FromToRotation( Vector3.Up, RvUtility.EngineDirection( leftKnee - rightKnee ).Normal );
			builder.AddHingeJoint( parentIndex, index, frame.WithRotation( rotation ), new Transform( Vector3.Zero, rotation ) )
				.WithTwistLimit( -5, 135 );
			return true;
		}

		return false;
	}
}
