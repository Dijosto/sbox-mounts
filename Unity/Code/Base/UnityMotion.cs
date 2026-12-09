using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;

namespace Unity.Base;

/// <summary>
/// The motions a game's own scripts give the objects of a model: a propeller that spins, a part that bobs,
/// a mesh swapped for the next as a flipbook. A model carries them as its data, each on a bone.
/// </summary>
[Sandbox.ModelEditor.GameData( "unity_motions" )]
public sealed class UnityMotions
{
	public UnityMotion[] Motions { get; set; } = [];

	/// <summary>
	/// The objects of the prefab that hold particle systems and have bones of their own, by their index among the
	/// prefab's objects, and each one's bone: the systems go where the bones are animated and moved to.
	/// </summary>
	public int[] CarrierNodes { get; set; } = [];
	public string[] CarrierBones { get; set; } = [];

	/// <summary>
	/// The body groups of parts the prefab's clips switch on and off, and whether each is on as the prefab rests:
	/// a group's first choice is as it rests, its second the other way.
	/// </summary>
	public string[] SwitchGroups { get; set; } = [];
	public bool[] SwitchRest { get; set; } = [];

	/// <summary>
	/// The triggers of the prefab's animator, by name, and the clips each plays in turn, joined by commas: the
	/// last plays on.
	/// </summary>
	public string[] Triggers { get; set; } = [];
	public string[] TriggerClips { get; set; } = [];

	/// <summary>
	/// The clips the game's own script plays by number, each by name: empty where a number plays none.
	/// </summary>
	public string[] States { get; set; } = [];

	/// <summary>
	/// For each animation that switches parts, when each group is on.
	/// </summary>
	public UnitySwitchClip[] SwitchClips { get; set; } = [];

	/// <summary>
	/// The objects holding particle systems that the clips switch on and off, and whether each is on as the
	/// prefab rests.
	/// </summary>
	public int[] SwitchNodes { get; set; } = [];
	public bool[] SwitchNodeRest { get; set; } = [];
}

/// <summary>
/// When an animation has each of a model's switched groups on: a '1' or '0' for each of its frames, or nothing
/// for a group it leaves as it rests.
/// </summary>
public sealed class UnitySwitchClip
{
	public string Animation { get; set; }
	public float Rate { get; set; } = 30;
	public string[] Timelines { get; set; } = [];

	/// <summary>
	/// The same for each object holding particle systems that the clips switch.
	/// </summary>
	public string[] NodeTimelines { get; set; } = [];
}

/// <summary>
/// One motion a script gives a bone: in turns, along a curve over and over, or once.
/// </summary>
public sealed class UnityMotion
{
	public enum Kinds
	{
		/// <summary>Turns at a steady rate, in degrees a second.</summary>
		Spin,
		/// <summary>Turns by the curve, so many degrees for each unit of it.</summary>
		Turn,
		/// <summary>Is as big as the curve says, against how big it was made.</summary>
		Scale,
		/// <summary>Moves from one offset to another along the curve.</summary>
		Move,
		/// <summary>Shows one of its bones at a time, so many a second.</summary>
		Frames,
		/// <summary>Is shown only while the curve is at one or more.</summary>
		Blink,
		/// <summary>Is coloured between two colours along the curve, which its material plays: on no bone, it only
		/// needs the time since the object was made.</summary>
		Colour,
		/// <summary>Has its picture slide across it. Its material does this alone, so a model carries no such motion.</summary>
		Scroll
	}

	/// <summary>
	/// What a motion that plays once does when it is over.
	/// </summary>
	public enum Ends
	{
		Stay,
		Hide,
		Restart
	}

	public Kinds Kind { get; set; }

	/// <summary>
	/// The bone moved, or one bone for each frame.
	/// </summary>
	public string[] Bones { get; set; } = [];

	/// <summary>
	/// How long the curve takes to run, in seconds.
	/// </summary>
	public float Duration { get; set; } = 1;

	/// <summary>
	/// The curve's keys, four numbers each: time, value, and the slopes it is entered and left at.
	/// </summary>
	public float[] Curve { get; set; } = [];

	public bool Loop { get; set; } = true;
	public Ends End { get; set; }

	/// <summary>
	/// How much faster than its duration it runs: a number picked between these two.
	/// </summary>
	public float FastestRate { get; set; } = 1;
	public float SlowestRate { get; set; } = 1;

	/// <summary>
	/// Whether each copy starts at a point picked at random.
	/// </summary>
	public bool RandomStart { get; set; }

	/// <summary>
	/// The axis turned about, in the bone's own space, and how many degrees it turns: a second, or for each
	/// unit of the curve. Starts turned by between these two angles.
	/// </summary>
	public Vector3 Axis { get; set; }
	public float Degrees { get; set; }
	public float LeastStart { get; set; }
	public float MostStart { get; set; }

	/// <summary>
	/// The offsets moved between, in the space of the bone above.
	/// </summary>
	public Vector3 From { get; set; }
	public Vector3 To { get; set; }

	/// <summary>
	/// How big the bone was made, which a scale the curve gives is taken against.
	/// </summary>
	public float MadeSize { get; set; } = 1;

	/// <summary>
	/// Frames shown a second, and whether each is picked at random.
	/// </summary>
	public float Rate { get; set; }
	public bool RandomFrames { get; set; }

	internal UnityCurve ReadCurve()
	{
		var curve = new UnityCurve { Keys = new UnityCurve.Key[Curve.Length / 4] };
		for ( int i = 0; i < curve.Keys.Length; i++ ) curve.Keys[i] = new( Curve[i * 4], Curve[i * 4 + 1], Curve[i * 4 + 2], Curve[i * 4 + 3] );
		return curve;
	}

	internal static float[] WriteCurve( UnityCurve curve )
	{
		var keys = new float[curve.Keys.Length * 4];
		for ( int i = 0; i < curve.Keys.Length; i++ )
		{
			var key = curve.Keys[i];
			(keys[i * 4], keys[i * 4 + 1], keys[i * 4 + 2], keys[i * 4 + 3]) = (key.Time, key.Value, Finite( key.InSlope ), Finite( key.OutSlope ));
		}
		return keys;
	}

	// The engine keeps a model's data as text, which has no endless numbers: a slope that steep holds the
	// key's value, as an endless one does.
	const float Steepest = 1e9f;
	static float Finite( float slope ) => float.IsNaN( slope ) ? 0 : Math.Clamp( slope, -Steepest, Steepest );
}

/// <summary>
/// Plays the motions a model's own scripts gave its objects, on top of what it is animated to do.
/// </summary>
[Title( "Scripted Motion" ), Category( "Unity" ), Icon( "animation" )]
public sealed class UnityMotionPlayer : Component
{
	SkinnedModelRenderer renderer;
	Model played;
	PlayingMotion[] playing = [];

	// Whether the model's materials play a colour from when the object was made, and need to be told the time.
	bool clock;

	// Every bone a motion moves or carries, parents first, and what each is given this frame.
	int[] moved = [];
	Transform[] posed = [];
	Vector3[] shifts = [];
	Rotation[] turns = [];
	float[] sizes = [];

	/// <summary>
	/// Draws a model on an object: one whose scripts move it gets what plays their motions. One that may be
	/// given other models later can be made ready for them whatever this one does.
	/// </summary>
	public static ModelRenderer Draw( GameObject on, Model model, bool ready = false )
	{
		if ( !ready && (model is null || model.BoneCount == 0 || !model.HasData<UnityMotions>()) )
		{
			var still = on.AddComponent<ModelRenderer>();
			still.Model = model;
			UnityGameMount.AddParticles( on, model );
			return still;
		}
		var renderer = on.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		on.GetOrAddComponent<UnityMotionPlayer>();
		return renderer;
	}

	/// <summary>
	/// Plays the motions of whatever model a renderer is given.
	/// </summary>
	public static UnityMotionPlayer Follow( SkinnedModelRenderer renderer, bool particles = true )
	{
		if ( !renderer.IsValid() ) return null;
		var player = renderer.GameObject.GetOrAddComponent<UnityMotionPlayer>( false );
		player.ShowsParticles = particles;
		player.Enabled = true;
		return player;
	}

	/// <summary>
	/// Whether the particle systems of the prefab the model is made of are shown with it, those that start by
	/// themselves. Not for an effect, which makes all of its own.
	/// </summary>
	public bool ShowsParticles { get; set; } = true;

	GameObject particles;

	// What holds particle systems: given by an effect, or made for the model's prefab; and those of them the
	// model's bones carry, each with its bone.
	readonly Dictionary<int, GameObject> given = [];
	Dictionary<int, GameObject> made;
	(GameObject Host, int Bone)[] carrying = [];

	// The model's switched groups, and the choice each is at.
	UnityMotions switchData;
	int[] switchedTo = [];
	bool[] isMoved = [];
	bool posedOnce;

	/// <summary>
	/// Has the model's bones carry the objects holding its prefab's particle systems, by the index of each one's
	/// object among the prefab's.
	/// </summary>
	internal void Carry( Dictionary<int, GameObject> hosts )
	{
		foreach ( var (node, host) in hosts ) given[node] = host;
		played = null;
	}

	void Load()
	{
		played = renderer?.Model;
		held.Clear();
		playing = [];
		moved = [];
		carrying = [];
		switchData = null;
		switchedTo = [];
		posedOnce = false;
		clock = false;
		started = Time.Now;
		if ( particles.IsValid() ) particles.Destroy();
		made = null;
		particles = ShowsParticles ? UnityGameMount.AddParticles( GameObject, played, out made ) : null;
		if ( played is null || played.IsError || played.GetData<UnityMotions>() is not { } data ) return;

		var carried = new List<(GameObject, int)>();
		for ( int i = 0; i < data.CarrierNodes.Length && i < data.CarrierBones.Length; i++ )
		{
			if ( played.Bones.GetBone( data.CarrierBones[i] ) is not { } bone ) continue;
			if ( given.TryGetValue( data.CarrierNodes[i], out var host ) || (made is not null && made.TryGetValue( data.CarrierNodes[i], out host )) ) carried.Add( (host, bone.Index) );
		}
		carrying = [.. carried];
		isMoved = new bool[played.Bones.AllBones.Count];
		switchData = data.SwitchGroups.Length > 0 || data.SwitchNodes.Length > 0 ? data : null;
		switchedTo = new int[data.SwitchGroups.Length];
		if ( data.Motions.Length == 0 ) return;

		var bones = played.Bones;
		var list = new List<PlayingMotion>();
		var touched = new SortedSet<int>();
		foreach ( var motion in data.Motions )
		{
			if ( motion.Kind == UnityMotion.Kinds.Colour )
			{
				clock = true;
				continue;
			}
			var found = motion.Bones.Select( name => bones.GetBone( name )?.Index ?? -1 ).ToArray();
			if ( found.Length == 0 || found.Any( i => i < 0 ) ) continue;
			list.Add( new PlayingMotion( motion, found ) );
			foreach ( int bone in found ) touched.Add( bone );
		}

		// A bone carries everything below it.
		var all = bones.AllBones;
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( all[i].Parent is { } parent && touched.Contains( parent.Index ) ) touched.Add( i );
		}
		playing = [.. list];
		moved = [.. touched];
		foreach ( int bone in moved ) isMoved[bone] = true;
		posed = new Transform[all.Count];
		shifts = new Vector3[all.Count];
		turns = new Rotation[all.Count];
		sizes = new float[all.Count];
	}

	float started;

	// The clips a trigger has still to play after the one playing.
	readonly Queue<string> next = [];

	/// <summary>
	/// Plays what the prefab's animator plays when the game sets a trigger: the clips in turn, the last playing
	/// on. One the animator doesn't know is played as the clip of that name, or the one whose name ends in it.
	/// False when the model has neither.
	/// </summary>
	public bool Trigger( string name, string after = null )
	{
		if ( !renderer.IsValid() || renderer.Model is not { } model || string.IsNullOrEmpty( name ) ) return false;
		string[] clips = null;
		if ( model.GetData<UnityMotions>() is { } data )
		{
			int at = Array.FindIndex( data.Triggers, t => string.Equals( t, name, StringComparison.OrdinalIgnoreCase ) );
			if ( at >= 0 && at < data.TriggerClips.Length ) clips = data.TriggerClips[at].Split( ',' );
		}
		if ( clips is null && Clip( model, name ) is { } clip ) clips = [clip];
		if ( clips is null ) return false;
		resting = after;
		// A clip played once goes back to what was given to follow it.
		Play( clips[0], clips.Length == 1 && !string.IsNullOrEmpty( after ) && !string.Equals( after, clips[0], StringComparison.OrdinalIgnoreCase ) ? [after] : clips[1..] );
		return true;
	}

	/// <summary>
	/// The animation of a model by its name, or the first whose name ends in it.
	/// </summary>
	public static string Clip( Model model, string name )
	{
		if ( model is null || string.IsNullOrEmpty( name ) ) return null;
		string ending = null;
		for ( int i = 0; i < model.AnimationCount; i++ )
		{
			string one = model.GetAnimationName( i );
			if ( string.Equals( one, name, StringComparison.OrdinalIgnoreCase ) ) return one;
			if ( ending is null && one.EndsWith( name, StringComparison.OrdinalIgnoreCase ) ) ending = one;
		}
		return ending;
	}

	/// <summary>
	/// Plays a clip, and after it any given: the last plays on.
	/// </summary>
	public void Play( string clip, params string[] then )
	{
		if ( !renderer.IsValid() ) renderer = GetComponent<SkinnedModelRenderer>();
		if ( !renderer.IsValid() || string.IsNullOrEmpty( clip ) ) return;
		next.Clear();
		foreach ( var one in then ) next.Enqueue( one );
		Start( clip );
	}

	void Start( string clip )
	{
		renderer.Sequence.Name = clip;
		renderer.Sequence.Looping = next.Count == 0;
		renderer.Sequence.Time = 0;
		startedAt = Time.Now;
	}

	// When the clip playing was started, the clip to go back to after a trigger's, and the clips held at their
	// end beneath it that only switch parts.
	float startedAt;
	string resting;
	readonly List<string> held = [];

	// A clip shorter than this only switches parts: a state of the prefab, not a motion.
	const float Instant = 0.05f;

	void Advance()
	{
		var name = renderer.Sequence.Name;
		if ( string.IsNullOrEmpty( name ) || Time.Now <= startedAt ) return;
		if ( !(renderer.Sequence.Duration > Instant) )
		{
			// One that only switches parts is held beneath what plays on.
			held.Remove( name );
			held.Add( name );
			if ( held.Count > 8 ) held.RemoveAt( 0 );
			if ( next.Count > 0 ) Start( next.Dequeue() );
			else if ( resting is not null && !string.Equals( resting, name, StringComparison.OrdinalIgnoreCase ) ) Start( resting );
			return;
		}
		if ( next.Count > 0 && renderer.Sequence.IsFinished ) Start( next.Dequeue() );
	}

	protected override void OnEnabled()
	{
		renderer = GetComponent<SkinnedModelRenderer>();
		played = null;
	}

	// A model given is taken up before the frame is drawn, so that what is made of it is made outside the drawing.
	protected override void OnUpdate()
	{
		if ( !renderer.IsValid() || renderer.SceneModel is not { } scene || !scene.IsValid() ) return;
		if ( !ReferenceEquals( renderer.Model, played ) )
		{
			renderer.ClearPhysicsBones();
			Load();
		}
		Advance();
		Switch();
	}

	/// <summary>
	/// Clips held at their end beneath the one playing, last first: the parts they switch stay so where the
	/// playing clip doesn't switch them (a boss's damage, whatever it does).
	/// </summary>
	public string[] Layers { get; set; } = [];

	UnitySwitchClip Find( string name )
	{
		UnitySwitchClip clip = null;
		foreach ( var one in switchData.SwitchClips )
		{
			if ( string.Equals( one.Animation, name, StringComparison.OrdinalIgnoreCase ) ) clip = one;
		}
		return clip;
	}

	// Whether a layer switches a group on at its end, or null where none of them switches it: those given first,
	// then the states the triggers left it in.
	bool? Layered( int group )
	{
		for ( int i = Layers.Length - 1; i >= 0; i-- )
		{
			if ( Layers[i] is null || Find( Layers[i] ) is not { } layer ) continue;
			if ( group < layer.Timelines.Length && layer.Timelines[group] is { Length: > 0 } line ) return line[^1] == '1';
		}
		for ( int i = held.Count - 1; i >= 0; i-- )
		{
			if ( Find( held[i] ) is not { } layer ) continue;
			if ( group < layer.Timelines.Length && layer.Timelines[group] is { Length: > 0 } line ) return line[^1] == '1';
		}
		return null;
	}

	// The parts the playing animation has switched on, and the rest as the layers leave them or the prefab rests.
	void Switch()
	{
		if ( switchData is null ) return;
		var clip = Find( renderer.Sequence.Name );
		int frame = clip is null ? 0 : (int)(renderer.Sequence.Time * clip.Rate);
		// The particle systems the clips switch: on as the clip has them, or as the prefab rests.
		for ( int i = 0; i < switchData.SwitchNodes.Length; i++ )
		{
			int node = switchData.SwitchNodes[i];
			if ( !given.TryGetValue( node, out var host ) && (made is null || !made.TryGetValue( node, out host )) ) continue;
			bool on = switchData.SwitchNodeRest[i];
			if ( clip is not null && i < clip.NodeTimelines.Length && clip.NodeTimelines[i] is { Length: > 0 } nodeLine ) on = nodeLine[Math.Clamp( frame, 0, nodeLine.Length - 1 )] == '1';
			if ( host.IsValid() && host.Enabled != on ) host.Enabled = on;
		}

		for ( int g = 0; g < switchData.SwitchGroups.Length && g < switchedTo.Length; g++ )
		{
			int choice = 0;
			if ( clip is not null && g < clip.Timelines.Length && clip.Timelines[g] is { Length: > 0 } line )
			{
				bool on = line[Math.Clamp( frame, 0, line.Length - 1 )] == '1';
				choice = on == switchData.SwitchRest[g] ? 0 : 1;
			}
			else if ( (Layers.Length > 0 || held.Count > 0) && Layered( g ) is { } layered ) choice = layered == switchData.SwitchRest[g] ? 0 : 1;
			if ( switchedTo[g] == choice ) continue;
			switchedTo[g] = choice;
			renderer.SetBodyGroup( switchData.SwitchGroups[g], choice );
		}
	}

	// The particle systems go where their bones were put: by the scripts' motions, or by the animation. Where
	// the animation puts a bone is known once the frame's animation is worked out.
	void Carry( SceneModel scene )
	{
		if ( carrying.Length == 0 ) return;
		var all = renderer.Model.Bones.AllBones;
		var model = scene.Transform;
		foreach ( var (host, bone) in carrying )
		{
			if ( !host.IsValid() || bone >= all.Count ) continue;
			Transform world;
			if ( posedOnce && isMoved[bone] ) world = model.ToWorld( posed[bone] );
			else if ( !renderer.TryGetBoneTransformAnimation( all[bone], out world ) ) continue;
			host.WorldPosition = world.Position;
			host.WorldRotation = world.Rotation;
		}
	}

	protected override void OnPreRender()
	{
		if ( !renderer.IsValid() || renderer.SceneModel is not { } scene || !scene.IsValid() ) return;
		if ( !ReferenceEquals( renderer.Model, played ) )
		{
			renderer.ClearPhysicsBones();
			Load();
		}
		float time = Time.Now - started;
		if ( clock ) scene.Attributes.Set( "UnityTime", time );
		if ( moved.Length == 0 )
		{
			Carry( scene );
			return;
		}

		foreach ( int bone in moved ) (shifts[bone], turns[bone], sizes[bone]) = (Vector3.Zero, Rotation.Identity, 1);
		foreach ( var one in playing ) one.Apply( time, shifts, turns, sizes );

		// Each bone as animated, in the model's space; then moved, and carried by its parent as moved.
		var all = renderer.Model.Bones.AllBones;
		var model = scene.Transform;
		foreach ( int index in moved )
		{
			var bone = all[index];
			var animated = Animated( model, bone );
			Transform parentAnimated = bone.Parent is { } parent ? Animated( model, parent ) : global::Transform.Zero;
			var local = bone.Parent is null ? animated : parentAnimated.ToLocal( animated );
			local = new Transform( local.Position + shifts[index], local.Rotation * turns[index], local.Scale * sizes[index] );
			var above = bone.Parent is { } carrier ? (Array.IndexOf( moved, carrier.Index ) >= 0 ? posed[carrier.Index] : parentAnimated) : global::Transform.Zero;
			posed[index] = bone.Parent is null ? local : above.ToWorld( local );
			scene.SetBoneOverride( index, posed[index] );
		}
		posedOnce = true;
		Carry( scene );
	}

	// Where a bone is put by what the model is animated to do, in the model's space.
	Transform Animated( Transform model, BoneCollection.Bone bone )
	{
		return renderer.TryGetBoneTransformAnimation( bone, out var world ) ? model.ToLocal( world ) : bone.LocalTransform;
	}

	protected override void OnDisabled()
	{
		if ( renderer.IsValid() ) renderer.ClearPhysicsBones();
		played = null;
	}
}

/// <summary>
/// Plays a game's scripted motions on objects of the scene rather than on a model's bones: the objects that hold
/// particle systems are turned, moved and sized with the objects the scripts move, as the systems were in the game.
/// </summary>
public sealed class UnityRigPlayer : Component
{
	/// <summary>
	/// The objects moved, parents first, and where each rests within its parent.
	/// </summary>
	internal GameObject[] Objects = [];
	internal Transform[] Rests = [];

	/// <summary>
	/// Each motion, with the object it moves.
	/// </summary>
	internal (UnityMotion Motion, int Object)[] Motions = [];

	/// <summary>
	/// The frames of a clip the objects play, if any: where each one is within its parent, frame by frame.
	/// </summary>
	internal List<Transform[]> Frames;
	internal float FrameRate = 30;
	internal bool Loops;

	PlayingMotion[] playing = [];
	Vector3[] shifts = [];
	Rotation[] turns = [];
	float[] sizes = [];
	float started;

	protected override void OnEnabled()
	{
		started = Time.Now;
		playing = Motions.Select( m => new PlayingMotion( m.Motion, [m.Object] ) ).ToArray();
		shifts = new Vector3[Objects.Length];
		turns = new Rotation[Objects.Length];
		sizes = new float[Objects.Length];
		Move();
	}

	protected override void OnUpdate() => Move();

	void Move()
	{
		float time = Time.Now - started;
		for ( int i = 0; i < Objects.Length; i++ ) (shifts[i], turns[i], sizes[i]) = (Vector3.Zero, Rotation.Identity, 1);
		foreach ( var one in playing ) one.Apply( time, shifts, turns, sizes );
		// Where the clip has each object now, between its two nearest frames.
		Transform[] from = Rests, to = Rests;
		float between = 0;
		if ( Frames is { Count: > 0 } )
		{
			float at = time * FrameRate;
			int count = Frames.Count;
			if ( Loops && count > 1 ) at %= count - 1;
			at = Math.Clamp( at, 0, count - 1 );
			int first = (int)at;
			from = Frames[first];
			to = Frames[Math.Min( first + 1, count - 1 )];
			between = at - first;
		}

		for ( int i = 0; i < Objects.Length; i++ )
		{
			if ( !Objects[i].IsValid() ) continue;
			var rest = global::Transform.Lerp( from[i], to[i], between, false );
			Objects[i].LocalTransform = new Transform( rest.Position + shifts[i], rest.Rotation * turns[i], rest.Scale * MathF.Max( sizes[i], 0.0001f ) );
		}
	}
}

/// <summary>
/// Switches objects on and off as a game's clip does, frame by frame from when it starts: the particle systems a
/// prefab's animation shows only for part of it.
/// </summary>
public sealed class UnitySwitches : Component
{
	internal (GameObject Object, bool[] On)[] Switched = [];
	internal float FrameRate = 30;
	internal bool Loops;
	float started;

	protected override void OnEnabled() => started = Time.Now;

	protected override void OnUpdate()
	{
		int frame = (int)((Time.Now - started) * FrameRate);
		foreach ( var (target, on) in Switched )
		{
			if ( !target.IsValid() || on.Length == 0 ) continue;
			bool shown = on[Loops ? frame % on.Length : Math.Min( frame, on.Length - 1 )];
			if ( target.Enabled != shown ) target.Enabled = shown;
		}
	}
}

/// <summary>
/// One motion as it plays: on which bones, or objects, at what rate and from where it starts. What it gives them
/// each moment is added to what they are given: a shift, a turn and a size each.
/// </summary>
internal sealed class PlayingMotion
{
	public UnityMotion Motion;
	public UnityCurve Curve;
	public int[] Bones;
	public float Rate, Start, Angle;
	public int Frame = -1;
	public float NextFrame;

	public PlayingMotion( UnityMotion motion, int[] bones )
	{
		Motion = motion;
		Curve = motion.ReadCurve();
		Bones = bones;
		Rate = Random.Shared.Float( MathF.Min( motion.SlowestRate, motion.FastestRate ), MathF.Max( motion.SlowestRate, motion.FastestRate ) );
		Start = motion.RandomStart ? Random.Shared.Float( 0, 1 ) : 0;
		Angle = Random.Shared.Float( motion.LeastStart, MathF.Max( motion.LeastStart, motion.MostStart ) );
		if ( motion.RandomStart && motion.Kind == UnityMotion.Kinds.Spin ) Angle += Random.Shared.Float( 0, 360 );
	}

	public void Apply( float time, Vector3[] shifts, Rotation[] turns, float[] sizes )
	{
		var one = this;
		var motion = one.Motion;
		if ( motion.Kind == UnityMotion.Kinds.Spin )
		{
			turns[one.Bones[0]] *= Rotation.FromAxis( motion.Axis, one.Angle + time * motion.Degrees * one.Rate );
			return;
		}

		if ( motion.Kind == UnityMotion.Kinds.Frames )
		{
			Flip( time, sizes );
			return;
		}

		float through = one.Start + time * one.Rate / MathF.Max( motion.Duration, 0.001f );
		bool over = !motion.Loop && through >= 1;
		if ( motion.Loop || (over && motion.End == UnityMotion.Ends.Restart) ) through -= MathF.Floor( through );
		else through = MathF.Min( through, 1 );
		float value = one.Curve.Evaluate( through );
		int bone = one.Bones[0];
		switch ( motion.Kind )
		{
			case UnityMotion.Kinds.Turn:
				turns[bone] *= Rotation.FromAxis( motion.Axis, value * motion.Degrees );
				break;
			case UnityMotion.Kinds.Scale:
				sizes[bone] *= value / MathF.Max( motion.MadeSize, 0.0001f );
				break;
			case UnityMotion.Kinds.Move:
				shifts[bone] += Vector3.Lerp( motion.From, motion.To, value, false );
				break;
			case UnityMotion.Kinds.Blink:
				if ( value < 1 ) sizes[bone] = 0;
				break;
		}
		if ( over && motion.End == UnityMotion.Ends.Hide ) sizes[bone] = 0;
	}

	void Flip( float time, float[] sizes )
	{
		var one = this;
		var motion = one.Motion;
		int count = one.Bones.Length;
		float rate = MathF.Max( motion.Rate * one.Rate, 0.001f );
		int frame;
		if ( motion.RandomFrames )
		{
			if ( one.Frame < 0 || time >= one.NextFrame )
			{
				one.Frame = Random.Shared.Int( 0, count - 1 );
				one.NextFrame = time + 1 / rate;
			}
			frame = one.Frame;
		}
		else
		{
			int first = motion.RandomStart ? (int)(one.Start * count) : 0;
			int step = (int)(time * rate) + first;
			if ( motion.Loop ) frame = step % count;
			else if ( step < count ) frame = step;
			else frame = motion.End switch
			{
				UnityMotion.Ends.Hide => -1,
				UnityMotion.Ends.Restart => 0,
				_ => count - 1
			};
		}
		for ( int i = 0; i < count; i++ )
		{
			if ( i != frame ) sizes[one.Bones[i]] = 0;
		}
	}
}

/// <summary>
/// A motion one of a game's scripts gives an object, as the mount reads it, before it is put on the model's bones.
/// Rotations and offsets are in Unity's terms, in the object's own space and its parent's.
/// </summary>
internal sealed class ScriptedMotion
{
	public UnityMotion.Kinds Kind;

	/// <summary>
	/// The object moved: its index in the hierarchy.
	/// </summary>
	public int Target;

	/// <summary>
	/// For a blink, the renderer shown and hidden; for frames, the renderer whose mesh or sprite is swapped,
	/// and what it is swapped between.
	/// </summary>
	public UnityAsset Renderer;
	public UnityAsset[] Frames = [];

	public UnityCurve Curve = new();
	public float Duration = 1;
	public bool Loop = true;
	public UnityMotion.Ends End;
	public float FastestRate = 1, SlowestRate = 1;
	public bool RandomStart;

	public System.Numerics.Vector3 Axis;
	public float Degrees, LeastStart, MostStart;
	public System.Numerics.Vector3 From, To;
	public float Rate;
	public bool RandomFrames;

	/// <summary>
	/// The colours a part is coloured between, and how fast a picture slides across it, a second, in Unity's terms.
	/// </summary>
	public Color FirstColour = Color.White, LastColour = Color.White;
	public System.Numerics.Vector2 Scroll;

	/// <summary>
	/// Where a sliding picture starts and the offset past which it goes back there (the game's ScrollTexture min and
	/// max), and whether its picture is mirrored across and up.
	/// </summary>
	public System.Numerics.Vector2 ScrollRange = new( 0, 1 ), ScrollFlip;
}

/// <summary>
/// What a script makes of a part's material: a picture that slides, or a colour that changes along a curve.
/// </summary>
internal sealed record MaterialChange( Vector2 Scroll, bool Pulses, Color First, Color Last, float[] Points, float Length, bool Loops )
{
	/// <summary>
	/// A slide as the game's ScrollTexture keeps it, in Unity's offsets: <see cref="Scroll"/> is how fast along one
	/// axis; it starts at x, going back to x as it passes y; the picture mirrored on the axes <see cref="ScrollFlip"/> has.
	/// </summary>
	public Vector2 ScrollRange { get; init; } = new( 0, 1 );
	public Vector2 ScrollFlip { get; init; }

	/// <summary>
	/// How many points of the curve the material keeps.
	/// </summary>
	public const int PointCount = 32;

	public string Key => $"{Scroll}|{ScrollRange}|{ScrollFlip}|{Pulses}|{First}|{Last}|{Length}|{Loops}|{string.Join( ",", Points ?? [] )}";
}
