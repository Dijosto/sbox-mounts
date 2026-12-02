using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// A view model sequence: an arm clip, an additive arm clip on top if set, and the clip the weapon's parts play (the
/// arm clip's name if not set; parts without it stay at rest). A transition moves the arms from the first pose of the
/// <paramref name="From"/> clip to the first pose of the arm clip, over <paramref name="Duration"/> seconds along
/// <paramref name="Ease"/>, and pushes them away from the camera by <see cref="PushDistance"/> times
/// <paramref name="Push"/> on the way.
/// </summary>
internal readonly record struct WeaponSequence( string Name, string Clip, string Layer = null, string PartClip = null, bool Looping = false,
	string From = null, float Duration = 0, Func<float, float> Ease = null, Func<float, float> Push = null )
{
	/// <summary>
	/// The arms' resting pose with the weapon raised.
	/// </summary>
	public const string RestClip = "idlepose_shoulder";

	/// <summary>
	/// The arms' pose aiming down the sights, which puts the weapon's pos_ironsight bone on the camera's axis.
	/// </summary>
	public const string AimClip = "idlepose_ironsight";

	/// <summary>
	/// The arms' pose sprinting, the weapon lowered across the body.
	/// </summary>
	public const string SprintClip = "idlepose_sprint";

	/// <summary>
	/// Raising the sights pushes the weapon out into the middle of the screen, then pulls it back to the eye, settling
	/// just past it; lowering them pushes it out first, then drops it back to the shoulder. The second move starts a
	/// little before the first ends.
	/// </summary>
	const float RaiseTime = 0.35f;
	const float LowerTime = 0.25f;

	/// <summary>
	/// How far the weapon is pushed out, in meters.
	/// </summary>
	public const float PushDistance = 0.05f;

	/// <summary>
	/// How far through a transition its first move ends; the second starts as far from the end.
	/// </summary>
	const float FirstMoveEnds = 0.6f;

	static Func<float, float> First( Func<float, float> ease ) => t => ease( Math.Min( t / FirstMoveEnds, 1 ) );
	static Func<float, float> Second( Func<float, float> ease ) => t => ease( Math.Max( (t - (1 - FirstMoveEnds)) / FirstMoveEnds, 0 ) );

	/// <summary>
	/// Out with the first move, back with the second.
	/// </summary>
	static Func<float, float> OutAndBack( Func<float, float> outward, Func<float, float> back ) => t => First( outward )( t ) - Second( back )( t );

	/// <summary>
	/// An ease out that overshoots by about 5% two thirds of the way through and settles at 1 (an "ease out back").
	/// </summary>
	static float Settle( float t )
	{
		const float overshoot = 1.2f;
		var u = t - 1;
		return 1 + (overshoot + 1) * u * u * u + overshoot * u * u;
	}

	// A property rather than a field: hotloading keeps static fields' old values, so models built after a code reload
	// would miss new sequences
	public static IReadOnlyList<WeaponSequence> All =>
	[
		new( "idle", RestClip, Layer: "add_idle_shoulder", Looping: true ),
		new( "deploy", "equip" ),
		new( "deploy_first", "first_equip" ),
		new( "fire", RestClip, Layer: "add_recoil_single_shot_shoulder", PartClip: "recoil_shoulder" ),
		new( "aim_idle", AimClip, Layer: "add_idle_ironsight", PartClip: RestClip, Looping: true ),
		new( "aim_fire", AimClip, Layer: "add_recoil_single_shot_ironsight", PartClip: "recoil_shoulder" ),
		new( "aim_in", AimClip, PartClip: RestClip, From: RestClip, Duration: RaiseTime,
			Ease: First( Sandbox.Utility.Easing.CubicOut ), Push: OutAndBack( Sandbox.Utility.Easing.CubicOut, Settle ) ),
		new( "aim_out", RestClip, PartClip: RestClip, From: AimClip, Duration: LowerTime,
			Ease: Second( Sandbox.Utility.Easing.EaseInOut ), Push: OutAndBack( Sandbox.Utility.Easing.EaseInOut, Sandbox.Utility.Easing.EaseInOut ) ),
		new( "reload", "reload" ),
		new( "reload_empty", "empty_reload" ),
		new( "holster", "unequip" ),

		// Moving: the bob of walking (crouched), jogging (the sandbox's walk) and walking aimed, and the lowered weapon
		// of a sprint with its way in and out
		new( "walk", RestClip, Layer: "add_walk_weapon_0", Looping: true ),
		new( "jog", RestClip, Layer: "add_jog_weapon_0", Looping: true ),
		new( "aim_walk", AimClip, Layer: "add_walk_weapon_ironsight_0", PartClip: RestClip, Looping: true ),
		new( "sprint", SprintClip, Layer: "add_sprint_weapon_0", PartClip: RestClip, Looping: true ),
		new( "sprint_in", "sprint_start", PartClip: RestClip ),
		new( "sprint_out", "sprint_stop", PartClip: RestClip ),

		// Leaving the ground, in the air and landing again
		new( "jump", RestClip, Layer: "add_jump_up_weapon" ),
		new( "fall", RestClip, Layer: "add_jump_down_loop", Looping: true ),
		new( "land", RestClip, Layer: "add_landing_normal_0" ),
	];
}

/// <summary>
/// An animated piece of a weapon model: the player's arms, or a part of the weapon.
/// </summary>
internal sealed class WeaponRigPart
{
	readonly AnimSet _clips;
	readonly AnimRig _clipRig;
	readonly int[] _fromClip;
	readonly Dictionary<string, AnimClip> _decoded = new( StringComparer.Ordinal );

	/// <param name="name">Prefixes the part's bone names in the model; null for the arms, whose names are kept.</param>
	/// <param name="clipRig">The rig the clips index bones of, matched to <paramref name="rig"/> by name.</param>
	/// <param name="skinnedBones">For the arms, the bones their meshes are skinned to: only those are kept.</param>
	public WeaponRigPart( string name, AnimRig rig, AnimSet clips, AnimRig clipRig, IReadOnlyList<RedResourceRef> meshes, IReadOnlyCollection<string> skinnedBones = null )
	{
		Name = name;
		Rig = rig;
		Meshes = meshes;
		SkinnedBones = skinnedBones ?? [];
		_clips = clips;
		_clipRig = clipRig ?? rig;
		_fromClip = Enumerable.Range( 0, rig.Count ).Select( b => _clipRig.IndexOf( rig.BoneNames[b] ) ).ToArray();
	}

	public string Name { get; }

	public AnimRig Rig { get; }

	public IReadOnlyList<RedResourceRef> Meshes { get; }

	public IReadOnlyCollection<string> SkinnedBones { get; }

	public bool IsArms => Name is null;

	public string BoneName( int bone ) => IsArms ? Rig.BoneNames[bone] : $"{Name}/{Rig.BoneNames[bone]}";

	/// <summary>
	/// A clip, decoded once. Null if the part has none of that name.
	/// </summary>
	public AnimClip Clip( string name )
	{
		if ( _clips is null || !_clips.Contains( name ) ) return null;
		if ( !_decoded.TryGetValue( name, out var clip ) )
			_decoded[name] = clip = _clips.Decode( name, _clipRig );

		return clip;
	}

	/// <summary>
	/// The part's bones local to their parents at a time into a clip, held at the clip's end after it. Bones the clip
	/// doesn't reach stay at rest, or unchanged for an additive clip.
	/// </summary>
	public Transform[] Pose( string clip, float time )
	{
		var source = Clip( clip );
		if ( source is null ) return Rig.Reference.ToArray();

		var sampled = source.Sample( time );
		var pose = new Transform[Rig.Count];
		for ( var b = 0; b < pose.Length; b++ )
			pose[b] = _fromClip[b] >= 0 ? sampled[_fromClip[b]] : source.IsAdditive ? AnimClip.Identity : Rig.Reference[b];

		return pose;
	}
}

/// <summary>
/// The bones of a weapon model, in game space: the arms' (those their meshes use, the weapon slot, and their parents),
/// then each weapon part's after the part it hangs from.
/// </summary>
/// <remarks>
/// Weapon parts hang from each other by bone name: a part whose root is "x_plug" attaches to another part's "x_slot",
/// and the receiver, which has no plug, to the arms' weapon slot (or is the root, without arms). The arms' root, or
/// the weapon's root part, is placed at an origin transform.
/// </remarks>
internal sealed class WeaponSkeleton
{
	public const string WeaponSlot = "WeaponRight";
	public const string CameraBone = "Torso_fppCamera_Aim_JNT";
	public const string SightBone = "pos_ironsight";

	/// <summary>
	/// Blend indices are bytes.
	/// </summary>
	public const int MaxBones = 256;

	const float FrameRate = 30;

	readonly Dictionary<(WeaponRigPart Part, int Bone), int> _indices = [];
	readonly Dictionary<WeaponRigPart, int> _attachments = [];
	readonly Transform _origin;
	readonly DeformationGraph _deformations;

	/// <param name="arms">The arms, or null for the weapon alone.</param>
	/// <param name="deformations">The constraints that place the arms' helper joints, if any.</param>
	public WeaponSkeleton( WeaponRigPart arms, IReadOnlyList<WeaponRigPart> weapon, Transform origin, DeformationGraph deformations = null )
	{
		_origin = origin;
		_deformations = deformations;

		var parts = new List<WeaponRigPart>();
		if ( arms is not null )
		{
			parts.Add( arms );
			AddBones( arms, UsedBones( arms ) );
		}

		// Each part after the one it hangs from; a part whose slot is missing hangs from the weapon slot
		var pending = weapon.ToList();
		while ( pending.Count > 0 )
		{
			var next = pending.FirstOrDefault( p => Slot( p, weapon ) is not { } slot || parts.Contains( slot.Part ) ) ?? pending[0];
			pending.Remove( next );

			var parent = Slot( next, weapon ) is { } at && parts.Contains( at.Part ) ? IndexOf( at.Part, at.Bone )
				: arms is not null ? IndexOf( arms, arms.Rig.IndexOf( WeaponSlot ) ) : -1;

			parts.Add( next );
			_attachments[next] = parent;
			AddBones( next, Enumerable.Range( 0, next.Rig.Count ).ToHashSet() );
		}

		Parts = parts;
		if ( Bones.Count > MaxBones ) throw new InvalidDataException( $"Weapon model has {Bones.Count} bones, over {MaxBones}." );
	}

	public IReadOnlyList<WeaponRigPart> Parts { get; }

	public List<(WeaponRigPart Part, int Bone)> Bones { get; } = [];

	public List<int> Parents { get; } = [];

	public int IndexOf( WeaponRigPart part, int bone ) => _indices.GetValueOrDefault( (part, bone), -1 );

	public string Name( int bone ) => Bones[bone].Part.BoneName( Bones[bone].Bone );

	/// <summary>
	/// For the view model: the first-person camera's place in the arms' rest pose, which becomes the origin.
	/// </summary>
	public static Transform CameraOrigin( WeaponRigPart arms )
	{
		var rest = arms.Rig.ToModel( arms.Pose( WeaponSequence.RestClip, 0 ) );
		var camera = arms.Rig.IndexOf( CameraBone ) is >= 0 and var bone ? rest[bone].Position : new Vector3( 0, 0, 1.6f );
		return new Transform( -camera );
	}

	/// <summary>
	/// For the weapon alone: turned as the arms hold it at rest, so it points forward and upright.
	/// </summary>
	public static Transform HeldOrigin( WeaponRigPart arms )
	{
		var rest = arms.Rig.ToModel( arms.Pose( WeaponSequence.RestClip, 0 ) );
		return new Transform( Vector3.Zero, arms.Rig.IndexOf( WeaponSlot ) is >= 0 and var slot ? rest[slot].Rotation : Rotation.Identity );
	}

	/// <summary>
	/// Every bone's transform local to its model parent, from each part's pose.
	/// </summary>
	public Transform[] Locals( Func<WeaponRigPart, Transform[]> pose )
	{
		var poses = Parts.ToDictionary( p => p, pose );
		var locals = new Transform[Bones.Count];
		for ( var i = 0; i < locals.Length; i++ )
		{
			var (part, bone) = Bones[i];
			var local = poses[part][bone];

			// The model's own roots are placed at the origin; other part roots sit on their slot
			if ( part.Rig.Parents[bone] < 0 && Parents[i] < 0 )
				local = _origin.ToWorld( local );

			locals[i] = local;
		}

		return locals;
	}

	public Transform[] ToModel( Transform[] locals )
	{
		var model = new Transform[locals.Length];
		for ( var i = 0; i < model.Length; i++ )
			model[i] = Parents[i] < 0 ? locals[i] : model[Parents[i]].ToWorld( locals[i] );

		return model;
	}

	/// <summary>
	/// A sequence's frames, local and in engine space, sampled evenly at about 30 per second; null if the arms lack
	/// its clips. Additive arm clips are baked onto their base pose; each part plays its clip in step with the arms. The
	/// aim pose is moved by <see cref="SightOffset"/>, and a transition to or from it by as much as it has blended. The
	/// forearms' and hands' helper joints are placed by the game's deformation graph (<see cref="DeformationGraph"/>).
	/// </summary>
	public (float FrameRate, Transform[][] Frames)? Bake( WeaponRigPart arms, WeaponSequence sequence )
	{
		var clip = arms.Clip( sequence.Clip );
		if ( clip is null || (sequence.From is not null && arms.Clip( sequence.From ) is null) ) return null;

		var layer = sequence.Layer is null ? null : arms.Clip( sequence.Layer );
		var partClip = sequence.PartClip ?? sequence.Clip;
		var duration = sequence.From is not null ? sequence.Duration : Math.Max( clip.Duration, layer?.Duration ?? 0 );
		if ( sequence.From is null )
		{
			foreach ( var part in Parts )
				if ( part != arms ) duration = Math.Max( duration, part.Clip( partClip )?.Duration ?? 0 );
		}

		if ( duration <= 0 ) duration = 1 / FrameRate;

		var sightOffset = SightOffset( arms );
		float Aim( string armClip ) => armClip == WeaponSequence.AimClip ? 1 : 0;

		var frames = new Transform[Math.Max( 2, (int)MathF.Round( duration * FrameRate ) + 1 )][];
		for ( var f = 0; f < frames.Length; f++ )
		{
			var time = duration * f / (frames.Length - 1);
			frames[f] = Locals( part =>
			{
				if ( part != arms ) return part.Pose( partClip, time );

				var weight = sequence.From is null ? 1 : sequence.Ease( time / duration );
				var pose = sequence.From is null
					? part.Pose( sequence.Clip, time )
					: AnimClip.Blend( part.Pose( sequence.From, 0 ), part.Pose( sequence.Clip, 0 ), weight );

				// The camera looks down +Y
				var aim = sequence.From is null ? Aim( sequence.Clip ) : Aim( sequence.From ) + (Aim( sequence.Clip ) - Aim( sequence.From )) * weight;
				var push = sequence.Push is null ? 0 : sequence.Push( time / duration ) * WeaponSequence.PushDistance;
				var shift = sightOffset * aim + new Vector3( 0, push, 0 );
				for ( var b = 0; b < pose.Length; b++ )
					if ( part.Rig.Parents[b] < 0 ) pose[b] = pose[b].WithPosition( pose[b].Position + shift );

				var posed = layer is null ? pose : AnimClip.Add( pose, part.Pose( sequence.Layer, time ) );
				_deformations?.Apply( posed );
				return posed;
			} ).Select( RedSpace.ToEngine ).ToArray();
		}

		return ((frames.Length - 1) / duration, frames);
	}

	/// <summary>
	/// How far to move the arms so the weapon's pos_ironsight bone lies on the camera's axis (+Y from the origin) in the
	/// aim pose. The game's ironsight poses put most weapons' sights there, but hold some off it, such as the Overture
	/// an inch to the right.
	/// </summary>
	Vector3 SightOffset( WeaponRigPart arms )
	{
		var sight = Enumerable.Range( 0, Bones.Count ).FirstOrDefault( i => Bones[i].Part != arms && Bones[i].Part.Rig.BoneNames[Bones[i].Bone] == SightBone, -1 );
		if ( sight < 0 || arms.Clip( WeaponSequence.AimClip ) is null ) return Vector3.Zero;

		var at = ToModel( Locals( p => p.Pose( p == arms ? WeaponSequence.AimClip : WeaponSequence.RestClip, 0 ) ) )[sight].Position;
		return new Vector3( -at.x, 0, -at.z );
	}

	void AddBones( WeaponRigPart part, HashSet<int> keep )
	{
		for ( var b = 0; b < part.Rig.Count; b++ )
		{
			if ( !keep.Contains( b ) ) continue;

			var parent = part.Rig.Parents[b] >= 0 ? IndexOf( part, part.Rig.Parents[b] ) : _attachments.GetValueOrDefault( part, -1 );
			_indices[(part, b)] = Bones.Count;
			Bones.Add( (part, b) );
			Parents.Add( parent );
		}
	}

	/// <summary>
	/// The bone of another part this part's root plugs into, if any.
	/// </summary>
	static (WeaponRigPart Part, int Bone)? Slot( WeaponRigPart part, IReadOnlyList<WeaponRigPart> weapon )
	{
		var root = part.Rig.BoneNames[0];
		if ( !root.EndsWith( "_plug", StringComparison.Ordinal ) ) return null;

		var slot = $"{root[..^"_plug".Length]}_slot";
		foreach ( var other in weapon )
			if ( other != part && other.Rig.IndexOf( slot ) is >= 0 and var bone ) return (other, bone);

		return null;
	}

	/// <summary>
	/// The arms' bones their meshes are skinned to and the weapon slot, with all their parents.
	/// </summary>
	static HashSet<int> UsedBones( WeaponRigPart arms )
	{
		var used = new HashSet<int>();
		foreach ( var name in arms.SkinnedBones.Append( WeaponSlot ) )
			for ( var b = arms.Rig.IndexOf( name ); b >= 0 && used.Add( b ); b = arms.Rig.Parents[b] ) { }

		return used;
	}
}
