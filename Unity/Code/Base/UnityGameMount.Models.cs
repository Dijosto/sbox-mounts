using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;
using Matrix4x4 = System.Numerics.Matrix4x4;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	// Bone indices are bytes.
	const int MaxBones = 255;

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.Color] public Color32 Color;
	}

	struct SkinVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	/// <summary>
	/// A mesh or sprite drawn by one object of a hierarchy, with the materials of its renderer.
	/// </summary>
	readonly record struct Part( UnityHierarchy.Node Node, UnityAsset Renderer, UnityAsset Mesh, bool Skinned, long Order = long.MinValue )
	{
		public bool IsSprite => Mesh.ClassId == ClassId.Sprite;

		/// <summary>
		/// The mesh, when it is one Unity builds in and no bundle holds.
		/// </summary>
		public UnityMesh BuiltIn { get; init; }

		/// <summary>
		/// The submeshes drawn, when the mesh is one Unity merged out of many objects' meshes while building the game.
		/// Such a mesh is already where the scene has it, whatever the object's own transform.
		/// </summary>
		public int FirstSubMesh { get; init; }
		public int SubMeshCount { get; init; }
		public bool Merged => SubMeshCount > 0;

		/// <summary>
		/// Which of its object's pieces this is, when a script shows the pieces one at a time: each is drawn on
		/// a bone of its own under the object's. Less than zero for none.
		/// </summary>
		public int Piece { get; init; } = -1;

		/// <summary>
		/// The body group it is drawn in, when the model's clips switch it on and off: less than zero for none.
		/// </summary>
		public int Group { get; init; } = -1;
	}

	/// <summary>
	/// A motion a script gives an object, turned and moved in the engine's terms, on the bones named: in the space
	/// of a bone or object placed where the object is, turned as it is, with no size.
	/// </summary>
	internal UnityMotion EngineMotion( UnityHierarchy hierarchy, ScriptedMotion motion, string[] bones )
	{
		var node = hierarchy.Nodes[motion.Target];

		// Turning one way about an axis in Unity's space is turning about the mirrored axis in the engine's.
		var axis = motion.Axis.LengthSquared() > 0 ? -ToEngineDirection( System.Numerics.Vector3.Normalize( motion.Axis ) ) : Vector3.Up;

		// An offset is in the parent's space, as big as the parent is; a bone's space has no size.
		var parentWorld = node.Parent >= 0 ? hierarchy.Nodes[node.Parent].World : System.Numerics.Matrix4x4.Identity;
		var parentTurn = node.Parent >= 0 ? ToEngine( hierarchy.Nodes[node.Parent].WorldRotation ) : Rotation.Identity;
		Vector3 Offset( System.Numerics.Vector3 offset ) => parentTurn.Inverse * ToEngine( System.Numerics.Vector3.TransformNormal( offset, parentWorld ) );

		var scale = node.Scale;
		return new UnityMotion
		{
			Kind = motion.Kind,
			Bones = bones,
			Duration = motion.Duration,
			Curve = UnityMotion.WriteCurve( motion.Curve ),
			Loop = motion.Loop,
			End = motion.End,
			FastestRate = motion.FastestRate,
			SlowestRate = motion.SlowestRate,
			RandomStart = motion.RandomStart,
			Axis = axis,
			Degrees = motion.Degrees,
			LeastStart = motion.LeastStart,
			MostStart = motion.MostStart,
			From = Offset( motion.From ),
			To = Offset( motion.To ),
			MadeSize = (MathF.Abs( scale.X ) + MathF.Abs( scale.Y ) + MathF.Abs( scale.Z )) / 3,
			Rate = motion.Rate,
			RandomFrames = motion.RandomFrames
		};
	}

	/// <summary>
	/// A prefab or an imported model file: every mesh and sprite drawn under its root object, as one model.
	/// </summary>
	sealed class ModelLoader( UnityAsset root ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load()
		{
			// Where a prefab was left standing when it was made means nothing: it is put where it is wanted.
			var hierarchy = UnityHierarchy.FromGameObject( root );
			if ( hierarchy.Nodes.Count > 0 && hierarchy.Nodes[0].Position != default )
			{
				hierarchy.Nodes[0].Position = default;
				hierarchy.Place();
			}
			// The objects holding particle systems get bones of their own, for the systems to go where they are moved.
			var held = hierarchy.Nodes.Where( n => n.Components.Any( c => c.ClassId == ClassId.ParticleSystem ) ).Select( n => n.Index ).ToHashSet();
			return new ModelWriter( Host ) { Held = held }.Write( Path, hierarchy, prop: true );
		}
	}

	/// <summary>
	/// Makes a model of the meshes and sprites a hierarchy of objects draws.
	/// The objects that meshes are skinned to or sit on become its bones.
	/// </summary>
	sealed partial class ModelWriter( UnityGameMount Host )
	{
		/// <summary>
		/// Objects that hold something the model doesn't draw, particle systems: they get bones whenever the model
		/// has any, and what moves them counts as a motion of the model.
		/// </summary>
		public HashSet<int> Held { get; init; } = [];

		/// <summary>
		/// Makes a model of the objects marked as included, or of them all. Returns null if they draw nothing.
		/// A model that isn't animated has no bones: its meshes are left in their resting pose.
		/// A solid one can be stood on and hit: its meshes are its collision too. A prop is something to pick up
		/// and throw: it collides as the hull around its meshes.
		/// </summary>
		public Model Write( string name, UnityHierarchy hierarchy, bool[] included = null, bool animate = true, bool solid = false, bool prop = false )
		{
			allClips = animate ? AllClips( hierarchy, included ) : [];

			// A creature rests as it stands idle, not as its rig was drawn: what it holds is in its hands, and its
			// ragdoll goes limp from there. Its animations place every bone themselves, so they play the same.
			var rested = prop && IsCreature( hierarchy, hierarchy.Nodes.Select( n => n.Index ) ) ? PoseIdle( hierarchy ) : null;
			try
			{
				return WriteAt( name, hierarchy, included, animate, solid, prop );
			}
			finally
			{
				if ( rested is not null )
				{
					foreach ( var (node, position, rotation, scale) in rested ) (node.Position, node.Rotation, node.Scale) = (position, rotation, scale);
					hierarchy.Place();
				}
			}
		}

		/// <summary>
		/// A rig with a head and limbs.
		/// </summary>
		static bool IsCreature( UnityHierarchy hierarchy, IEnumerable<int> nodes )
		{
			var named = nodes.Select( n => hierarchy.Nodes[n].Name.ToLowerInvariant() ).ToList();
			return named.Any( n => n.Contains( "head" ) ) && named.Any( n => Limbs.Any( n.Contains ) );
		}

		/// <summary>
		/// Sets the hierarchy as the first frame of its idle clip has it, and gives back how it was.
		/// </summary>
		List<(UnityHierarchy.Node Node, System.Numerics.Vector3 Position, System.Numerics.Quaternion Rotation, System.Numerics.Vector3 Scale)> PoseIdle( UnityHierarchy hierarchy )
		{
			var idle = allClips.FirstOrDefault( c => Has( c.Clip.Name, "idle" ) && !Has( c.Clip.Name, "attack" ) );
			if ( idle.Clip is null ) idle = allClips.FirstOrDefault( c => Has( c.Clip.Name, "idle" ) );
			if ( idle.Clip is not { FrameCount: > 0 } clip ) return null;

			var was = new List<(UnityHierarchy.Node, System.Numerics.Vector3, System.Numerics.Quaternion, System.Numerics.Vector3)>();
			var moved = new HashSet<int>();
			var values = clip.Frame( 0 );
			foreach ( var track in clip.Tracks )
			{
				if ( UnityAnimation.Switches( track.Property ) || !idle.Targets.TryGetValue( track.Path, out int index ) ) continue;
				var node = hierarchy.Nodes[index];
				if ( moved.Add( index ) ) was.Add( (node, node.Position, node.Rotation, node.Scale) );
				var value = values.Slice( track.Curve, track.Property == UnityAnimation.Property.Rotation ? 4 : 3 );
				switch ( track.Property )
				{
					case UnityAnimation.Property.Position: node.Position = new( value[0], value[1], value[2] ); break;
					case UnityAnimation.Property.Scale: node.Scale = new( value[0], value[1], value[2] ); break;
					case UnityAnimation.Property.Rotation:
						var rotation = new System.Numerics.Quaternion( value[0], value[1], value[2], value[3] );
						if ( rotation.LengthSquared() > 0 ) node.Rotation = System.Numerics.Quaternion.Normalize( rotation );
						break;
					case UnityAnimation.Property.Euler: node.Rotation = FromEuler( value, track.RotationOrder ); break;
				}
			}
			if ( was.Count == 0 ) return null;
			hierarchy.Place();
			return was;
		}

		static bool Has( string text, string part ) => text.Contains( part, StringComparison.OrdinalIgnoreCase );

		Model WriteAt( string name, UnityHierarchy hierarchy, bool[] included, bool animate, bool solid, bool prop )
		{
			// What the clips switch on and off: the parts below are drawn, each set in a body group of its own.
			switchClips = ReadSwitches( hierarchy, allClips );
			var switchedOn = switchClips.SelectMany( c => c.On ).Where( s => Array.IndexOf( s.Value, true ) >= 0 ).Select( s => s.Key ).ToHashSet();

			var parts = FindParts( hierarchy, included, out bool animated, switchedOn: switchedOn );
			DropHidden( hierarchy, parts );
			groups = [];
			rendererRest.Clear();
			if ( switchClips.Count > 0 ) parts = Group( hierarchy, parts );

			// A prefab the game keeps switched off until it wants it draws nothing as it is. It is shown as it
			// would be switched on.
			if ( parts.Count == 0 && included is null )
			{
				parts = FindParts( hierarchy, null, out animated, switchedOff: true );
				groups = [];
			}
			if ( parts.Count == 0 ) return null;

			motions = animate ? Moving( hierarchy, parts, included ) : [];
			animated |= motions.Count > 0;

			var builder = Model.Builder.WithName( name );
			var bones = animated && animate ? AddBones( builder, hierarchy, parts ) : null;
			if ( solid || prop ) (solidVertices, solidIndices) = ([], []);
			ragdollPoints = prop && bones is not null ? [] : null;
			(drawn, corners) = (null, []);

			// Each group's first choice is how it rests, which is how the model is drawn until a clip switches it.
			for ( int g = 0; g < groups.Count; g++ )
			{
				builder.AddMesh( null, GroupName( g ), 0 );
				builder.AddMesh( null, GroupName( g ), 1 );
			}
			foreach ( var part in parts ) AddPart( builder, hierarchy, part, bones );
			if ( bones is not null && drawn is { } box && bones.Count + 2 <= MaxBones )
			{
				corners = new Transform[2];
				for ( int i = 0; i < corners.Length; i++ )
				{
					var corner = i == 0 ? box.Mins : box.Maxs;
					builder.AddBone( i == 0 ? "bounds_min" : "bounds_max", corner, rootPlace.Rotation, rootBone );
					corners[i] = new Transform( rootPlace.Rotation.Inverse * (corner - rootPlace.Position), Rotation.Identity );
				}
			}
			if ( bones is not null ) AddAnimations( builder, hierarchy, bones, included );
			int[] carriers = bones is null ? [] : [.. Held.Where( boneNames.ContainsKey ).Order()];
			// The objects holding particle systems that the clips switch, with the objects that switch each.
			var switchedHeld = new List<(int Node, int[] Chain, bool Resting)>();
			if ( switchClips.Count > 0 )
			{
				var switching = switchClips.SelectMany( c => c.On.Keys ).ToHashSet();
				foreach ( int held in Held.Order() )
				{
					var chain = new List<int>();
					for ( int index = held; index >= 0; index = hierarchy.Nodes[index].Parent ) if ( switching.Contains( index ) ) chain.Add( index );
					if ( chain.Count > 0 ) switchedHeld.Add( (held, [.. chain], chain.All( n => hierarchy.Nodes[n].Active )) );
				}
			}

			// What the animator plays when the game sets each of its triggers.
			var triggers = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
			if ( bones is not null && animate )
			{
				foreach ( var node in hierarchy.Nodes )
				{
					if ( included is not null && !included[node.Index] ) continue;
					foreach ( var component in node.Components )
					{
						foreach ( var (trigger, clips) in Triggers( component ) ) triggers.TryAdd( trigger, clips );
					}
				}
			}

			// The clips the game's script plays by number.
			var states = bones is not null && animate ? Host.ReadStates( hierarchy, included ) : [];

			if ( bones is not null && (motions.Count > 0 || carriers.Length > 0 || groups.Count > 0 || switchedHeld.Count > 0 || triggers.Count > 0 || states.Length > 0) )
			{
				builder.WithData( new UnityMotions
				{
					States = states,
					Triggers = [.. triggers.Keys],
					TriggerClips = [.. triggers.Values.Select( c => string.Join( ",", c ) )],
					Motions = [.. motions.Select( m => Motion( hierarchy, m ) ).Where( m => m is not null )],
					CarrierNodes = carriers,
					CarrierBones = [.. carriers.Select( i => boneNames[i] )],
					SwitchGroups = [.. Enumerable.Range( 0, groups.Count ).Select( GroupName )],
					SwitchRest = [.. groups.Select( g => g.Resting )],
					SwitchClips = [.. switchClips.Select( c => new UnitySwitchClip
					{
						Animation = c.Clip.Name,
						Rate = c.Clip.FrameRate,
						Timelines = [.. groups.Select( g => Timeline( hierarchy, c.On, g.Nodes, c.Clip.FrameCount ) )],
						NodeTimelines = [.. switchedHeld.Select( h => Timeline( hierarchy, c.On, h.Chain, c.Clip.FrameCount ) )]
					} )],
					SwitchNodes = [.. switchedHeld.Select( h => h.Node )],
					SwitchNodeRest = [.. switchedHeld.Select( h => h.Resting )]
				} );
			}
			if ( prop && !AddRagdoll( builder, hierarchy, bones ) ) AddHull( builder );
			else if ( prop ) { }
			else if ( solidIndices is { Count: > 0 } )
			{
				builder.AddCollisionMesh( solidVertices, solidIndices );
				builder.AddTraceMesh( solidVertices, solidIndices );
			}
			return builder.Create();
		}

		List<(UnityAnimation Clip, Dictionary<uint, int> Targets)> allClips = [];

		// Each clip that switches objects on and off: each object's state at each of its frames.
		List<(UnityAnimation Clip, Dictionary<int, bool[]> On)> switchClips = [];

		// The sets of objects whose parts are switched together, and whether they are on as the prefab rests.
		List<(int[] Nodes, bool Resting)> groups = [];

		// Body group choices a model can have, two to a group.
		const int MostGroups = 32;

		static string GroupName( int group ) => $"switched{group}";

		internal static List<(UnityAnimation Clip, Dictionary<int, bool[]> On)> ReadSwitches( UnityHierarchy hierarchy, List<(UnityAnimation Clip, Dictionary<uint, int> Targets)> clips )
		{
			var found = new List<(UnityAnimation, Dictionary<int, bool[]>)>();
			foreach ( var (clip, targets) in clips )
			{
				var on = new Dictionary<int, bool[]>();
				foreach ( var track in clip.Tracks )
				{
					if ( !UnityAnimation.Switches( track.Property ) || !targets.TryGetValue( track.Path, out int node ) ) continue;
					var frames = new bool[clip.FrameCount];
					for ( int f = 0; f < frames.Length; f++ ) frames[f] = clip.Frame( f )[track.Curve] >= 0.5f;
					on[track.Property == UnityAnimation.Property.Enabled ? RendererKey( node ) : node] = frames;
				}

				// The game's scripts switch objects below the animated one by name when the clip calls them to.
				foreach ( var called in clip.Events )
				{
					bool enable = called.Function == "EnableObject";
					if ( !enable && called.Function != "DisableObject" || string.IsNullOrEmpty( called.Data ) ) continue;
					int node = Named( hierarchy, targets.Values, called.Data );
					if ( node < 0 ) continue;
					if ( !on.TryGetValue( node, out var frames ) )
					{
						frames = new bool[clip.FrameCount];
						Array.Fill( frames, hierarchy.Nodes[node].Active );
						on[node] = frames;
					}
					for ( int f = called.Frame; f < frames.Length; f++ ) frames[f] = enable;
				}
				if ( on.Count > 0 ) found.Add( (clip, on) );
			}
			return found;
		}

		/// <summary>
		/// What a clip switching an object's own renderer is kept under among the objects it switches: apart
		/// from the object, as it hides only that renderer and not the objects below.
		/// </summary>
		internal static int RendererKey( int node ) => -(node + 1);

		// How each renderer a clip switches rests when no clip switches it, by its key.
		readonly Dictionary<int, bool> rendererRest = [];

		bool Resting( UnityHierarchy hierarchy, int key ) => key >= 0 ? hierarchy.Nodes[key].Active : rendererRest.GetValueOrDefault( key, true );

		static int Named( UnityHierarchy hierarchy, IEnumerable<int> nodes, string name )
		{
			int loose = -1;
			foreach ( int node in nodes.Order() )
			{
				var own = hierarchy.Nodes[node].Name;
				if ( own == name ) return node;
				if ( loose < 0 && string.Equals( own, name, StringComparison.OrdinalIgnoreCase ) ) loose = node;
			}
			return loose;
		}

		/// <summary>
		/// Puts each part a clip switches on and off in the body group of the objects that switch it. A part
		/// past as many groups as a model can have is drawn as it rests, or left out if it rests switched off.
		/// </summary>
		List<Part> Group( UnityHierarchy hierarchy, List<Part> parts )
		{
			var switched = switchClips.SelectMany( c => c.On.Keys ).ToHashSet();
			var known = new Dictionary<string, int>();
			var kept = new List<Part>( parts.Count );
			foreach ( var part in parts )
			{
				var chain = new List<int>();
				for ( int index = part.Node.Index; index >= 0; index = hierarchy.Nodes[index].Parent ) if ( switched.Contains( index ) ) chain.Add( index );
				if ( switched.Contains( RendererKey( part.Node.Index ) ) && part.Renderer.IsValid )
				{
					rendererRest[RendererKey( part.Node.Index )] = part.Renderer.Read().Bool( "m_Enabled" );
					chain.Add( RendererKey( part.Node.Index ) );
				}
				if ( chain.Count == 0 )
				{
					kept.Add( part );
					continue;
				}
				chain.Sort();
				bool rest = chain.All( n => Resting( hierarchy, n ) );
				var key = string.Join( ",", chain );
				if ( !known.TryGetValue( key, out int group ) )
				{
					if ( groups.Count >= MostGroups )
					{
						if ( rest ) kept.Add( part );
						continue;
					}
					group = known[key] = groups.Count;
					groups.Add( ([.. chain], rest) );
				}
				kept.Add( part with { Group = group } );
			}
			return kept;
		}

		/// <summary>
		/// Whether a group is on at each of a clip's frames, as '1' or '0'; empty if the clip doesn't switch it.
		/// </summary>
		string Timeline( UnityHierarchy hierarchy, Dictionary<int, bool[]> on, int[] nodes, int frames )
		{
			if ( !nodes.Any( on.ContainsKey ) ) return "";
			var line = new char[frames];
			for ( int f = 0; f < frames; f++ )
			{
				bool shown = true;
				foreach ( int node in nodes ) shown &= on.TryGetValue( node, out var states ) ? states[Math.Min( f, states.Length - 1 )] : Resting( hierarchy, node );
				line[f] = shown ? '1' : '0';
			}
			return new string( line );
		}

		/// <summary>
		/// Leaves out what one of the game's scripts keeps hidden and shows only for a moment.
		/// </summary>
		void DropHidden( UnityHierarchy hierarchy, List<Part> parts )
		{
			if ( Host.ShownBriefly is not { Length: > 0 } fields ) return;
			var hidden = new HashSet<UnityAsset>();
			foreach ( var node in hierarchy.Nodes )
			{
				foreach ( var component in node.Components )
				{
					if ( component.ClassId != ClassId.MonoBehaviour || component.Read() is not { } script ) continue;
					foreach ( string field in fields )
					{
						if ( script.Struct( field ) is { } pointer && !pointer.AsPointer().IsNull ) hidden.Add( component.Resolve( pointer.AsPointer() ) );
					}
				}
			}
			if ( hidden.Count > 0 ) parts.RemoveAll( part => hidden.Contains( part.Renderer ) || hidden.Contains( part.Node.GameObject ) );
		}

		// A hull is made around this many of a prop's vertices at most, and is never thinner than this.
		const int MostHullVertices = 256;
		const float ThinnestHull = 1;

		void AddHull( ModelBuilder builder )
		{
			if ( solidVertices.Count == 0 ) return;
			var bounds = BBox.FromPositionAndSize( solidVertices[0] );
			int stride = Math.Max( solidVertices.Count / MostHullVertices, 1 );
			var hull = new List<Vector3>();
			for ( int i = 0; i < solidVertices.Count; i++ )
			{
				bounds = bounds.AddPoint( solidVertices[i] );
				if ( i % stride == 0 ) hull.Add( solidVertices[i] );
			}

			// Something flat has no hull to speak of: it collides as a thin box.
			var size = bounds.Size;
			if ( MathF.Min( size.x, MathF.Min( size.y, size.z ) ) < ThinnestHull ) builder.AddCollisionBox( Vector3.Max( size, ThinnestHull ) / 2, bounds.Center );
			else builder.AddCollisionHull( hull );
		}

		List<Vector3> solidVertices;

		// A skinned prop's vertices with the bone that moves each most, to build its ragdoll from.
		List<(Vector3 Position, int Bone)> ragdollPoints;

		/// <summary>
		/// The points a body's hull is made around: the farthest out each way, then others spread through the rest.
		/// </summary>
		static Vector3[] HullPoints( List<Vector3> points )
		{
			if ( points.Count <= MostBodyHullPoints ) return [.. points];
			var chosen = new HashSet<int>();
			for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
			for ( int z = -1; z <= 1; z++ )
			{
				if ( x == 0 && y == 0 && z == 0 ) continue;
				var way = new Vector3( x, y, z );
				int best = 0;
				for ( int i = 1; i < points.Count; i++ ) if ( Vector3.Dot( points[i], way ) > Vector3.Dot( points[best], way ) ) best = i;
				chosen.Add( best );
			}
			int left = MostBodyHullPoints - chosen.Count;
			for ( int i = 0; i < left; i++ ) chosen.Add( (int)((long)i * points.Count / left) );
			return [.. chosen.Take( MostBodyHullPoints ).Select( i => points[i] )];
		}

		static readonly string[] Limbs = ["arm", "hand", "leg", "thigh", "calf", "foot", "shoulder", "wing", "fin"];

		static int Strongest( UnityMesh mesh, int index, int[] skinBones )
		{
			int best = 0;
			for ( int d = 1; d < 4; d++ ) if ( mesh.BoneWeights[index * 4 + d] > mesh.BoneWeights[index * 4 + best] ) best = d;
			return skinBones[mesh.BoneIndices[index * 4 + best]];
		}

		// A bone is a body of its own when it moves this many vertices, over this share of the model's size.
		const int FewestBodyVertices = 12;
		const float SmallestBodyShare = 0.1f;
		const int MostBodies = 24, FewestBodies = 4;
		// The engine makes no hull with more than about forty-five corners: a body's is made around fewer points.
		const int MostBodyHullPoints = 40;
		/// <summary>
		/// Which part of a creature a bone is, by its name.
		/// </summary>
		static string Kind( string bone )
		{
			var name = bone.ToLowerInvariant();
			if ( name.Contains( "head" ) || name.Contains( "neck" ) ) return "head";
			if ( name.Contains( "hand" ) || name.Contains( "finger" ) || name.Contains( "wrist" ) ) return "hand";
			if ( name.Contains( "foot" ) || name.Contains( "toe" ) || name.Contains( "ankle" ) ) return "foot";
			if ( name.Contains( "calf" ) || name.Contains( "knee" ) || name.Contains( "shin" ) || name.Contains( "thigh" ) || name.Contains( "leg" ) || name.Contains( "hip" ) ) return "leg";
			if ( name.Contains( "arm" ) || name.Contains( "elbow" ) || name.Contains( "shoulder" ) || name.Contains( "clavicle" ) ) return "arm";
			if ( name.Contains( "spine" ) || name.Contains( "chest" ) || name.Contains( "pelvis" ) || name.Contains( "root" ) || name.Contains( "belly" ) ) return "body";
			if ( name.Contains( "tail" ) ) return "tail";
			return null;
		}

		/// <summary>
		/// How far a joint swings and twists, by the part it moves: a back bends little, a shoulder much, a knee
		/// or elbow barely twists.
		/// </summary>
		static (float Swing, float Twist) Bend( string bone )
		{
			var name = bone.ToLowerInvariant();
			if ( name.Contains( "calf" ) || name.Contains( "knee" ) || name.Contains( "shin" ) || name.Contains( "elbow" ) || name.Contains( "forearm" ) || (name.Contains( "arm" ) && !name.Contains( "upper" ) && !name.Contains( "shoulder" )) ) return (50, 8);
			return Kind( bone ) switch
			{
				"body" => (20, 10),
				"head" => (35, 30),
				"arm" or "leg" => (70, 30),
				"hand" or "foot" => (35, 15),
				"tail" => (40, 20),
				_ => (45, 25)
			};
		}

		/// <summary>
		/// A skinned prop limp as a ragdoll: a body around the vertices each of its larger bones moves, the
		/// smaller bones' vertices given to the bone above them, each body jointed to the nearest above it.
		/// The game has no ragdolls of its own, so they are made from how the skin is weighted.
		/// </summary>
		bool AddRagdoll( ModelBuilder builder, UnityHierarchy hierarchy, Dictionary<int, int> bones )
		{
			if ( ragdollPoints is not { Count: > 0 } || bones is null ) return false;

			// Only a creature goes limp: a rig with a head and limbs. A machine's moving parts stay as they are.
			if ( !IsCreature( hierarchy, bones.Keys ) ) return false;

			// Each bone's object, parent bone and place at rest. A piece's bone is its object's.
			int count = bones.Count;
			var nodeOf = new int[count];
			foreach ( var (node, bone) in bones ) nodeOf[bone] = node;
			var parentOf = new int[count];
			var rest = new Transform[count];
			for ( int b = 0; b < count; b++ )
			{
				var node = hierarchy.Nodes[nodeOf[b]];
				parentOf[b] = node.Parent >= 0 && bones.TryGetValue( node.Parent, out int up ) ? up : -1;
				rest[b] = new Transform( Host.ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ) );
			}
			var pieceOwner = pieceBones.ToDictionary( p => p.Value, p => bones.GetValueOrDefault( p.Key.Node ) );

			var points = Enumerable.Range( 0, count ).Select( _ => new List<Vector3>() ).ToArray();
			var all = BBox.FromPositionAndSize( ragdollPoints[0].Position );
			foreach ( var (position, bone) in ragdollPoints )
			{
				int owner = bone < count ? bone : pieceOwner.GetValueOrDefault( bone );
				points[owner].Add( position );
				all = all.AddPoint( position );
			}
			float size = MathF.Max( all.Size.x, MathF.Max( all.Size.y, all.Size.z ) );

			// From the tips in: a bone too small to be a body gives its vertices to its parent.
			bool[] body = null;
			for ( float share = SmallestBodyShare; share < 1; share *= 1.5f )
			{
				var held = points.Select( p => new List<Vector3>( p ) ).ToArray();
				body = new bool[count];
				for ( int b = count - 1; b >= 0; b-- )
				{
					if ( held[b].Count == 0 ) continue;
					var extent = BBox.FromPoints( held[b] ).Size;
					bool large = held[b].Count >= FewestBodyVertices && MathF.Max( extent.x, MathF.Max( extent.y, extent.z ) ) >= size * share;
					if ( large || parentOf[b] < 0 ) body[b] = true;
					else
					{
						held[parentOf[b]].AddRange( held[b] );
						held[b].Clear();
					}
				}
				if ( body.Count( x => x ) <= MostBodies )
				{
					points = held;
					break;
				}
				body = null;
			}
			if ( body is null || body.Count( x => x ) < FewestBodies ) return false;

			// Bodies are added parents first; joints know them by that order.
			HitboxSetBuilder hitboxes = null;
			var index = new int[count];
			int bodies = 0;
			for ( int b = 0; b < count; b++ )
			{
				index[b] = -1;
				if ( !body[b] ) continue;
				var local = points[b].Select( p => rest[b].PointToLocal( p ) ).ToList();
				var hull = HullPoints( local );
				var bounds = BBox.FromPoints( local );
				var added = builder.AddBody( boneName: boneNames[nodeOf[b]] ).SetBindPose( rest[b] );
				if ( hull.Length < 4 || MathF.Min( bounds.Size.x, MathF.Min( bounds.Size.y, bounds.Size.z ) ) < ThinnestHull )
					added.AddBox( Vector3.Max( bounds.Size, ThinnestHull ) / 2, new Transform( bounds.Center ) );
				else added.AddHull( hull );
				index[b] = bodies++;

				// What is hit is told by the part of the body it is on.
				var kind = Kind( hierarchy.Nodes[nodeOf[b]].Name );
				var hitbox = (hitboxes ??= builder.AddHitboxSet()).AddBox( boneNames[nodeOf[b]], boneNames[nodeOf[b]], bounds );
				if ( kind is not null ) hitbox.AddTag( kind );
			}

			// Each body hangs from the nearest above it, at its own bone, free to swing as far as a limb would.
			int first = Array.FindIndex( index, i => i >= 0 );
			for ( int b = 0; b < count; b++ )
			{
				if ( index[b] < 0 || b == first ) continue;
				int above = parentOf[b];
				while ( above >= 0 && index[above] < 0 ) above = parentOf[above];
				if ( above < 0 ) above = first;
				var (swing, twist) = Bend( hierarchy.Nodes[nodeOf[b]].Name );
				builder.AddBallJoint( index[above], index[b], rest[above].ToLocal( rest[b] ), rest[b].ToLocal( rest[b] ) )
					.WithSwingLimit( swing )
					.WithTwistLimit( -twist, twist );
			}
			return true;
		}

		// What the game's scripts move in the model being made, and the bones its objects and pieces became.
		List<ScriptedMotion> motions = [];
		Dictionary<int, string> boneNames = [];
		Dictionary<(int Node, int Piece), int> pieceBones = [];

		// The renderers whose materials a script changes, and how.
		Dictionary<UnityAsset, MaterialChange> changed = [];

		/// <summary>
		/// The motions the game's scripts give what the model draws. A part a script shows one piece at a time,
		/// or now and then, is split into pieces that each get a bone.
		/// </summary>
		List<ScriptedMotion> Moving( UnityHierarchy hierarchy, List<Part> parts, bool[] included )
		{
			var found = new List<ScriptedMotion>();
			changed = [];
			Host.ReadMotions( hierarchy, found );
			if ( found.Count == 0 ) return found;

			// A motion counts only if something drawn moves with it.
			var drawnUnder = new bool[hierarchy.Nodes.Count];
			foreach ( var part in parts )
			{
				for ( int index = part.Node.Index; index >= 0 && !drawnUnder[index]; index = hierarchy.Nodes[index].Parent ) drawnUnder[index] = true;
			}
			foreach ( int held in Held )
			{
				for ( int index = held; index >= 0 && !drawnUnder[index]; index = hierarchy.Nodes[index].Parent ) drawnUnder[index] = true;
			}

			var kept = new List<ScriptedMotion>();
			foreach ( var motion in found )
			{
				if ( motion.Target < 0 || !drawnUnder[motion.Target] || (included is not null && !included[motion.Target]) ) continue;
				if ( motion.Kind == UnityMotion.Kinds.Frames )
				{
					int at = parts.FindIndex( p => p.Node.Index == motion.Target && p.Piece < 0 && !p.Skinned && (!motion.Renderer.IsValid || p.Renderer.Equals( motion.Renderer )) );
					if ( at < 0 || motion.Frames.Length == 0 ) continue;
					var shown = parts[at];
					parts.RemoveAt( at );
					for ( int i = 0; i < motion.Frames.Length; i++ ) parts.Insert( at + i, shown with { Mesh = motion.Frames[i], BuiltIn = null, Piece = i } );
				}
				else if ( motion.Kind is UnityMotion.Kinds.Colour or UnityMotion.Kinds.Scroll )
				{
					if ( !Change( hierarchy, parts, motion ) || motion.Kind == UnityMotion.Kinds.Scroll ) continue;
				}
				else if ( motion.Kind == UnityMotion.Kinds.Blink )
				{
					int at = parts.FindIndex( p => p.Renderer.Equals( motion.Renderer ) && p.Piece < 0 && !p.Skinned );
					if ( at < 0 ) continue;
					parts[at] = parts[at] with { Piece = 0 };
					motion.Target = parts[at].Node.Index;
				}
				kept.Add( motion );
			}
			return kept;
		}

		/// <summary>
		/// Notes how a script changes the materials of the parts it is given: the renderer it names, or what its
		/// object draws, or failing that what is drawn below it. False if it is given none.
		/// </summary>
		bool Change( UnityHierarchy hierarchy, List<Part> parts, ScriptedMotion motion )
		{
			var given = parts.FindAll( p => motion.Renderer.IsValid ? p.Renderer.Equals( motion.Renderer ) : p.Node.Index == motion.Target );
			if ( given.Count == 0 && !motion.Renderer.IsValid )
			{
				given = parts.FindAll( p =>
				{
					for ( int index = p.Node.Index; index >= 0; index = hierarchy.Nodes[index].Parent )
						if ( index == motion.Target ) return true;
					return false;
				} );
			}
			if ( given.Count == 0 ) return false;

			foreach ( var part in given )
			{
				var before = changed.GetValueOrDefault( part.Renderer );
				if ( motion.Kind == UnityMotion.Kinds.Scroll )
				{
					var scroll = new Vector2( motion.Scroll.X, motion.Scroll.Y );
					var range = new Vector2( motion.ScrollRange.X, motion.ScrollRange.Y );
					var flip = new Vector2( motion.ScrollFlip.X, motion.ScrollFlip.Y );
					changed[part.Renderer] = before is null
						? new MaterialChange( scroll, false, Color.White, Color.White, null, 1, true ) { ScrollRange = range, ScrollFlip = flip }
						: before with { Scroll = scroll, ScrollRange = range, ScrollFlip = flip };
					continue;
				}
				var points = new float[MaterialChange.PointCount];
				for ( int i = 0; i < points.Length; i++ ) points[i] = motion.Curve.Evaluate( i / (points.Length - 1f) );
				float length = motion.Duration / MathF.Max( motion.FastestRate, 0.0001f );
				var pulse = new MaterialChange( before?.Scroll ?? default, true, motion.FirstColour, motion.LastColour, points, length, motion.Loop );
				changed[part.Renderer] = pulse;
			}
			return true;
		}

		/// <summary>
		/// A motion as the model carries it: on its bones, turned and moved in the engine's terms.
		/// </summary>
		UnityMotion Motion( UnityHierarchy hierarchy, ScriptedMotion motion )
		{
			var node = hierarchy.Nodes[motion.Target];
			string[] bones;
			if ( motion.Kind == UnityMotion.Kinds.Colour ) bones = [];
			else if ( motion.Kind is UnityMotion.Kinds.Frames or UnityMotion.Kinds.Blink )
			{
				int count = motion.Kind == UnityMotion.Kinds.Frames ? motion.Frames.Length : 1;
				bones = new string[count];
				for ( int i = 0; i < count; i++ )
				{
					if ( !pieceBones.ContainsKey( (node.Index, i) ) || !boneNames.TryGetValue( node.Index, out var name ) ) return null;
					bones[i] = $"{name}~{i}";
				}
			}
			else if ( boneNames.TryGetValue( node.Index, out var name ) ) bones = [name];
			else return null;

			return Host.EngineMotion( hierarchy, motion, bones );
		}

		// The engine takes how big an animated model is from where its bones are, and doesn't draw one it
		// takes to be out of sight: a model whose meshes reach well past its bones, or whose bones are all
		// at one place, is drawn only if two more bones mark the corners of what it draws. They hang from
		// its first bone: here is that bone, what the model draws, and where the two rest within the bone.
		string rootBone;
		Transform rootPlace;
		BBox? drawn;
		Transform[] corners = [];
		List<int> solidIndices;

		/// <summary>
		/// Takes on the solid geometry of another model, so footing can be looked for across several.
		/// </summary>
		public void AddSolid( ModelWriter other )
		{
			if ( other.solidIndices is null ) return;
			solidVertices ??= [];
			solidIndices ??= [];
			int first = solidVertices.Count;
			solidVertices.AddRange( other.solidVertices );
			foreach ( int index in other.solidIndices ) solidIndices.Add( first + index );
		}

		/// <summary>
		/// Finds somewhere to stand on the solid geometry written or taken on: the flat spot nearest the given point with
		/// nothing above it, or failing that the least steep one. Returns false if the model has no ground at all.
		/// </summary>
		public bool TryFindFooting( Vector3 near, BBox bounds, out Vector3 footing )
		{
			footing = default;
			if ( solidIndices is null || solidIndices.Count == 0 ) return false;

			// Rings of points around the one asked for, each a stride further out.
			const float stride = 48, reach = 16, steepest = 12, tall = 72;
			float gentlest = float.PositiveInfinity;
			int rings = (int)(MathF.Max( bounds.Size.x, bounds.Size.y ) / 2 / stride);
			Span<float> heights = stackalloc float[5];
			for ( int ring = 0; ring <= rings; ring++ )
			{
				for ( int x = -ring; x <= ring; x++ )
				{
					for ( int y = -ring; y <= ring; y++ )
					{
						if ( Math.Max( Math.Abs( x ), Math.Abs( y ) ) != ring ) continue;
						var spot = new Vector2( near.x + x * stride, near.y + y * stride );

						// The ground under a standing player: its middle and four corners, all at about one height.
						heights.Fill( float.NegativeInfinity );
						for ( int i = 0; i < solidIndices.Count; i += 3 )
						{
							Vector3 a = solidVertices[solidIndices[i]], b = solidVertices[solidIndices[i + 1]], c = solidVertices[solidIndices[i + 2]];
							if ( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) < spot.x - reach || MathF.Min( a.x, MathF.Min( b.x, c.x ) ) > spot.x + reach ) continue;
							if ( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) < spot.y - reach || MathF.Min( a.y, MathF.Min( b.y, c.y ) ) > spot.y + reach ) continue;
							for ( int corner = 0; corner < 5; corner++ )
							{
								var point = spot + corner switch
								{
									1 => new Vector2( reach, reach ),
									2 => new Vector2( reach, -reach ),
									3 => new Vector2( -reach, reach ),
									4 => new Vector2( -reach, -reach ),
									_ => Vector2.Zero
								};
								if ( HeightOn( a, b, c, point ) is { } height && height > heights[corner] ) heights[corner] = height;
							}
						}

						float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
						foreach ( float height in heights )
						{
							lowest = MathF.Min( lowest, height );
							highest = MathF.Max( highest, height );
						}
						if ( float.IsNegativeInfinity( lowest ) ) continue;
						if ( highest - lowest < gentlest )
						{
							gentlest = highest - lowest;
							footing = new Vector3( spot.x, spot.y, highest );
						}
						if ( highest - lowest > steepest || IsObstructed( spot, reach, highest + steepest, highest + tall ) ) continue;
						footing = new Vector3( spot.x, spot.y, highest );
						return true;
					}
				}
			}
			return !float.IsPositiveInfinity( gentlest );
		}

		/// <summary>
		/// Whether any solid triangle reaches into the space a player would stand in.
		/// </summary>
		bool IsObstructed( Vector2 spot, float reach, float bottom, float top )
		{
			for ( int i = 0; i < solidIndices.Count; i += 3 )
			{
				Vector3 a = solidVertices[solidIndices[i]], b = solidVertices[solidIndices[i + 1]], c = solidVertices[solidIndices[i + 2]];
				if ( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) < spot.x - reach || MathF.Min( a.x, MathF.Min( b.x, c.x ) ) > spot.x + reach ) continue;
				if ( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) < spot.y - reach || MathF.Min( a.y, MathF.Min( b.y, c.y ) ) > spot.y + reach ) continue;
				if ( MathF.Max( a.z, MathF.Max( b.z, c.z ) ) < bottom || MathF.Min( a.z, MathF.Min( b.z, c.z ) ) > top ) continue;
				return true;
			}
			return false;
		}

		/// <summary>
		/// The height of a triangle above or below a point on the ground, if it lies over that point.
		/// </summary>
		static float? HeightOn( Vector3 a, Vector3 b, Vector3 c, Vector2 point )
		{
			float area = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
			if ( MathF.Abs( area ) < 1e-6f ) return null;
			float u = ((b.y - c.y) * (point.x - c.x) + (c.x - b.x) * (point.y - c.y)) / area;
			float v = ((c.y - a.y) * (point.x - c.x) + (a.x - c.x) * (point.y - c.y)) / area;
			float w = 1 - u - v;
			return u < 0 || v < 0 || w < 0 ? null : u * a.z + v * b.z + w * c.z;
		}

		public static bool DrawsSomething( UnityHierarchy hierarchy, bool[] included ) => FindParts( hierarchy, included, out _ ).Count > 0;

		static List<Part> FindParts( UnityHierarchy hierarchy, bool[] included, out bool animated, bool switchedOff = false, HashSet<int> switchedOn = null )
		{
			var parts = new List<Part>();
			var hidden = new bool[hierarchy.Nodes.Count];
			animated = false;
			// A renderer switched off as the prefab is made that a clip switches on.
			bool RendererOn( UnityHierarchy.Node node ) => switchedOn?.Contains( RendererKey( node.Index ) ) ?? false;
			foreach ( var node in hierarchy.Nodes )
			{
				hidden[node.Index] = !switchedOff && ((!node.Active && !(switchedOn?.Contains( node.Index ) ?? false)) || (node.Parent >= 0 && hidden[node.Parent]));
				if ( hidden[node.Index] || (included is not null && !included[node.Index]) ) continue;

				UnityAsset filter = default, renderer = default;
				foreach ( var component in node.Components )
				{
					switch ( component.ClassId )
					{
						case ClassId.Animator or ClassId.Animation:
							animated = true;
							break;
						case ClassId.MeshFilter:
							filter = component;
							break;
						case ClassId.MeshRenderer:
							renderer = component;
							break;
						case ClassId.SkinnedMeshRenderer:
							var skin = component.Read();
							var mesh = component.Resolve( skin.Pointer( "m_Mesh" ) );
							if ( !(skin.Bool( "m_Enabled" ) || RendererOn( node )) || mesh.ClassId != ClassId.Mesh ) break;
							bool skinned = skin.Array( "m_Bones" ).Length > 0;
							animated |= skinned;
							parts.Add( new( node, component, mesh, skinned ) );
							break;
						case ClassId.SpriteRenderer:
							var drawn = component.Read();
							var sprite = component.Resolve( drawn.Pointer( "m_Sprite" ) );
							if ( !(drawn.Bool( "m_Enabled" ) || RendererOn( node )) || sprite.ClassId != ClassId.Sprite ) break;
							parts.Add( new( node, component, sprite, false, ((long)drawn.Int( "m_SortingLayer" ) << 32) + drawn.Int( "m_SortingOrder" ) ) );
							break;
					}
				}

				if ( !filter.IsValid || !renderer.IsValid ) continue;
				var drawing = renderer.Read();
				if ( !(drawing.Bool( "m_Enabled" ) || RendererOn( node )) ) continue;
				var pointer = filter.Read().Pointer( "m_Mesh" );
				var shape = filter.Resolve( pointer );
				if ( shape.ClassId != ClassId.Mesh )
				{
					if ( UnityMesh.BuiltIn( filter, pointer ) is { } builtIn ) parts.Add( new( node, renderer, default, false ) { BuiltIn = builtIn } );
					continue;
				}
				var merged = drawing.Struct( "m_StaticBatchInfo" );
				parts.Add( new( node, renderer, shape, false ) { FirstSubMesh = merged?.Int( "firstSubMesh" ) ?? 0, SubMeshCount = merged?.Int( "subMeshCount" ) ?? 0 } );
			}

			// Sprites are drawn back to front in the order their renderers give, after the meshes.
			var ordered = new List<Part>( parts.Count );
			foreach ( var part in parts ) if ( !part.IsSprite ) ordered.Add( part );
			int meshes = ordered.Count;
			foreach ( var part in parts ) if ( part.IsSprite ) ordered.Add( part );
			ordered.Sort( meshes, ordered.Count - meshes, Comparer<Part>.Create( ( a, b ) => a.Order.CompareTo( b.Order ) ) );
			return ordered;
		}

		/// <summary>
		/// Adds a bone for each object a mesh needs, and for the objects above them. Returns each object's bone,
		/// or null if there are more than a model can have: then the meshes are left in their resting pose.
		/// </summary>
		Dictionary<int, int> AddBones( ModelBuilder builder, UnityHierarchy hierarchy, List<Part> parts )
		{
			var needed = new SortedSet<int>();
			void Need( int index )
			{
				for ( ; index >= 0 && needed.Add( index ); index = hierarchy.Nodes[index].Parent ) { }
			}

			foreach ( var part in parts )
			{
				// A skinned mesh goes where its bones are, wherever its own object was left: that object is a
				// bone only if some of the mesh has no other.
				var joints = part.Skinned ? part.Renderer.Read().Array( "m_Bones" ) : [];
				bool loose = joints.Length == 0;
				foreach ( UnityStruct bone in joints )
				{
					int joint = hierarchy.IndexOf( part.Renderer.Resolve( bone.AsPointer() ) );
					Need( joint );
					loose |= joint < 0;
				}
				if ( loose ) Need( part.Node.Index );
			}
			foreach ( var motion in motions ) Need( motion.Target );
			var pieces = new SortedSet<(int Node, int Piece)>();
			foreach ( var part in parts ) if ( part.Piece >= 0 ) pieces.Add( (part.Node.Index, part.Piece) );
			if ( needed.Count + pieces.Count > MaxBones ) return null;

			// What holds particle systems, if there is room for it.
			var withHeld = new SortedSet<int>( needed );
			foreach ( int held in Held )
			{
				for ( int index = held; index >= 0 && withHeld.Add( index ); index = hierarchy.Nodes[index].Parent ) { }
			}
			if ( withHeld.Count + pieces.Count <= MaxBones ) needed = withHeld;

			// Objects are listed parents first, so every bone's parent is added before it.
			var bones = new Dictionary<int, int>( needed.Count );
			var names = new Dictionary<int, string>( needed.Count );
			var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( int index in needed )
			{
				var node = hierarchy.Nodes[index];
				var name = used.Add( node.Name ) ? node.Name : $"{node.Name}_{index}";
				used.Add( name );
				names[index] = name;
				if ( bones.Count == 0 ) (rootBone, rootPlace) = (name, new Transform( Host.ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ) ));
				bones[index] = bones.Count;
				builder.AddBone( name, Host.ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ), node.Parent >= 0 ? names[node.Parent] : null );
			}

			// A piece shown one at a time hangs from its object, where the object is.
			pieceBones = [];
			foreach ( var (index, piece) in pieces )
			{
				var node = hierarchy.Nodes[index];
				var name = $"{names[index]}~{piece}";
				pieceBones[(index, piece)] = bones.Count + pieceBones.Count;
				builder.AddBone( name, Host.ToEngine( node.World.Translation ), ToEngine( node.WorldRotation ), names[index] );
			}
			boneNames = names;
			return bones;
		}

		void AddPart( ModelBuilder builder, UnityHierarchy hierarchy, Part part, Dictionary<int, int> bones )
		{
			var renderer = part.Renderer.Read();
			var materials = renderer.Array( "m_Materials" );
			var sprite = part.IsSprite ? UnitySprite.Read( part.Mesh ) : null;
			if ( part.IsSprite && sprite is null ) return;
			var source = part.BuiltIn ?? sprite?.Mesh ?? UnityMesh.Read( part.Mesh );
			var flip = new System.Numerics.Vector3( renderer.Bool( "m_FlipX" ) ? -1 : 1, renderer.Bool( "m_FlipY" ) ? -1 : 1, 1 );
			var placement = part.Merged ? Matrix4x4.Identity : part.Node.World;

			// Each bone's transform from the mesh's space to the model's, with the hierarchy at rest.
			Matrix4x4[] skin = null;
			int[] skinBones = null;
			if ( part.Skinned && source.BoneIndices is not null )
			{
				var joints = renderer.Array( "m_Bones" );
				skin = new Matrix4x4[source.BindPoses.Length];
				skinBones = new int[skin.Length];
				for ( int i = 0; i < skin.Length; i++ )
				{
					int joint = i < joints.Length ? hierarchy.IndexOf( part.Renderer.Resolve( ((UnityStruct)joints[i]).AsPointer() ) ) : -1;
					// A bone that isn't under the model's root leaves its vertices where the mesh's own object puts them.
					skin[i] = joint < 0 ? part.Node.World : source.BindPoses[i] * hierarchy.Nodes[joint].World;
					if ( joint < 0 ) joint = part.Node.Index;
					skinBones[i] = bones is null ? 0 : bones.GetValueOrDefault( joint );
				}
			}

			int count = source.VertexCount;
			var positions = new Vector3[count];
			var normals = new Vector3[count];
			for ( int v = 0; v < count; v++ )
			{
				System.Numerics.Vector3 position = (System.Numerics.Vector3)source.Positions[v] * flip;
				System.Numerics.Vector3 normal = source.Normals is null ? System.Numerics.Vector3.UnitY : source.Normals[v];
				if ( skin is null )
				{
					position = System.Numerics.Vector3.Transform( position, placement );
					normal = System.Numerics.Vector3.TransformNormal( normal, placement );
				}
				else
				{
					System.Numerics.Vector3 skinnedPosition = default, skinnedNormal = default;
					float total = 0;
					for ( int d = 0; d < 4; d++ )
					{
						float weight = source.BoneWeights[v * 4 + d];
						if ( weight <= 0 ) continue;
						var matrix = skin[source.BoneIndices[v * 4 + d]];
						skinnedPosition += System.Numerics.Vector3.Transform( position, matrix ) * weight;
						skinnedNormal += System.Numerics.Vector3.TransformNormal( normal, matrix ) * weight;
						total += weight;
					}
					position = total > 0 ? skinnedPosition / total : System.Numerics.Vector3.Transform( position, placement );
					normal = total > 0 ? skinnedNormal : System.Numerics.Vector3.TransformNormal( normal, placement );
				}
				positions[v] = Host.ToEngine( position );
				normals[v] = ToEngineDirection( normal ).Normal;
			}

			int rigidBone = bones is null ? -1 : part.Piece >= 0 && pieceBones.TryGetValue( (part.Node.Index, part.Piece), out int own ) ? own : bones.GetValueOrDefault( part.Node.Index );
			int firstSubMesh = part.Merged ? part.FirstSubMesh : 0;
			int lastSubMesh = part.Merged ? Math.Min( part.FirstSubMesh + part.SubMeshCount, source.SubMeshes.Length ) : source.SubMeshes.Length;
			for ( int s = firstSubMesh; s < lastSubMesh; s++ )
			{
				var subMesh = source.SubMeshes[s];
				if ( subMesh.IndexCount < 3 ) continue;

				// Keep only the vertices this part of the mesh uses.
				var remap = new Dictionary<int, int>();
				var used = new List<int>();
				var indices = new int[subMesh.IndexCount / 3 * 3];
				for ( int i = 0; i < indices.Length; i++ )
				{
					int vertex = source.Indices[subMesh.FirstIndex + i] + subMesh.BaseVertex;
					if ( !remap.TryGetValue( vertex, out int slot ) )
					{
						remap[vertex] = slot = used.Count;
						used.Add( vertex );
					}
					indices[i] = slot;
				}
				// Mirroring an axis turns every triangle to face the other way.
				for ( int i = 0; i < indices.Length; i += 3 ) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

				var bounds = BBox.FromPositionAndSize( positions[used[0]], 0 );
				foreach ( int vertex in used ) bounds = bounds.AddPoint( positions[vertex] );

				var pointer = materials.Length == 0 ? default : ((UnityStruct)materials[Math.Min( s - firstSubMesh, materials.Length - 1 )]).AsPointer();
				if ( sprite is null && Host.IsOverlay( part.Renderer.Resolve( pointer ) ) ) continue;
				// A mesh with colours of its own, under a material with no picture, is drawn in them.
				bool painted = sprite is null && source.Colors is not null && Host.IsUnpictured( part.Renderer.Resolve( pointer ) );
				var material = sprite is not null ? Host.LoadSpriteMaterial( sprite.Texture, part.Renderer.Resolve( pointer ), renderer.Rgba( "m_Color" ) )
					: painted ? Host.LoadPaintedMaterial( part.Renderer.Resolve( pointer ) )
					: Host.LoadMaterial( part.Renderer.Resolve( pointer ) );
				material = Host.PlaceMaterial( material, placement );
				if ( changed.TryGetValue( part.Renderer, out var change ) )
				{
					// The game slides only the renderer's first material, and only where its shader reads the slide.
					int slot = Math.Min( s - firstSubMesh, materials.Length - 1 );
					if ( change.Scroll != default && (slot != 0 || !Host.ReadsScroll( part.Renderer.Resolve( pointer ) )) )
						change = change with { Scroll = default };
					if ( change.Scroll != default || change.Pulses ) material = Host.ChangeMaterial( material, change );
				}
				Color32 Paint( int vertex ) => painted ? (Color32)new Color( source.Colors[vertex].x, source.Colors[vertex].y, source.Colors[vertex].z, 1 ) : Color32.White;
				drawn = drawn is { } so ? so.AddBBox( bounds ) : bounds;
				// The game outlines what its outlined shader draws with a second pass of the same mesh, as wide as each
				// vertex's alpha says (a mesh without colours is white to it).
				// An outline pushed out in the renderer's own space reaches as far as the renderer is scaled.
				float rendererScale = new System.Numerics.Vector3( part.Node.World.M11, part.Node.World.M12, part.Node.World.M13 ).Length();
				var outline = sprite is null ? Host.LoadOutlineMaterial( part.Renderer.Resolve( pointer ), rendererScale ) : null;
				bool evenWidth = outline is not null && Host.OutlinesEvenly( part.Renderer.Resolve( pointer ) );
				// Materials past the renderer's last part draw again over it: an outline, or a mark keeping outlines off it.
				if ( sprite is null && s == lastSubMesh - 1 )
				{
					for ( int extra = s - firstSubMesh + 1; extra < materials.Length; extra++ )
					{
						var over = part.Renderer.Resolve( ((UnityStruct)materials[extra]).AsPointer() );
						if ( Host.MarksOnly( over ) ) material = Host.MarkedMaterial( material );
						else if ( outline is null && Host.LoadOutlineMaterial( over ) is { } around ) (outline, evenWidth) = (around, true);
					}
				}
				Color32 Width( int vertex ) => new( 255, 255, 255, evenWidth || source.Colors is null ? (byte)255 : (byte)Math.Clamp( MathF.Round( source.Colors[vertex].w * 255 ), 0, 255 ) );
				for ( int pass = 0; pass < (outline is null ? 1 : 2); pass++ )
				{
					bool outlining = pass == 1;
					Func<int, Color32> colour = outlining ? Width : Paint;
					var mesh = new Mesh( outlining ? outline : material ) { Bounds = outlining ? bounds.Grow( 0.7f * Host.UnitsToInches ) : bounds };

					if ( bones is null )
					{
						var vertices = new Vertex[used.Count];
						for ( int i = 0; i < vertices.Length; i++ )
							vertices[i] = new() { Position = positions[used[i]], Normal = normals[used[i]], Uv = TexCoord( source, used[i] ), Color = colour( used[i] ) };
						mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
					}
					else
					{
						var vertices = new SkinVertex[used.Count];
						for ( int i = 0; i < vertices.Length; i++ )
						{
							int vertex = used[i];
							vertices[i] = new() { Position = positions[vertex], Normal = normals[vertex], Uv = TexCoord( source, vertex ), Color = colour( vertex ) };
							if ( skin is null )
							{
								vertices[i].Bones = new( (byte)rigidBone, 0, 0, 0 );
								vertices[i].Weights = new( 255, 0, 0, 0 );
							}
							else
							{
								SetWeights( ref vertices[i], source, vertex, skinBones );
								if ( !outlining ) ragdollPoints?.Add( (vertices[i].Position, Strongest( source, vertex, skinBones )) );
							}
						}
						mesh.CreateVertexBuffer<SkinVertex>( vertices.Length, vertices );
					}
					mesh.CreateIndexBuffer( indices.Length, indices );
					// Every mesh is of the first level of detail: a body group's choices are only ever there, so a mesh
					// put at every level would give the model levels further off that leave the switched parts out.
					if ( part.Group >= 0 ) builder.AddMesh( mesh, GroupName( part.Group ), groups[part.Group].Resting ? 0 : 1 );
					else builder.AddMesh( mesh, 0 );
				}

				// Sprites are pictures laid over the ground, not something to stand on.
				if ( solidVertices is null || sprite is not null ) continue;
				int first = solidVertices.Count;
				foreach ( int vertex in used ) solidVertices.Add( positions[vertex] );
				foreach ( int index in indices ) solidIndices.Add( first + index );
			}
		}

		// Textures are turned upright, so their V axis runs the other way.
		static Vector2 TexCoord( UnityMesh mesh, int vertex ) =>
			mesh.TexCoords is null ? default : new( mesh.TexCoords[vertex].x, 1 - mesh.TexCoords[vertex].y );

		static void SetWeights( ref SkinVertex vertex, UnityMesh mesh, int index, int[] skinBones )
		{
			Span<byte> bones = stackalloc byte[4];
			Span<byte> weights = stackalloc byte[4];
			bones.Clear();
			weights.Clear();
			float total = 0;
			for ( int d = 0; d < 4; d++ ) total += Math.Max( mesh.BoneWeights[index * 4 + d], 0 );
			int sum = 0, largest = 0;
			for ( int d = 0; d < 4; d++ )
			{
				float weight = Math.Max( mesh.BoneWeights[index * 4 + d], 0 );
				if ( weight <= 0 || total <= 0 ) continue;
				bones[d] = (byte)skinBones[mesh.BoneIndices[index * 4 + d]];
				weights[d] = (byte)MathF.Round( weight / total * 255 );
				if ( weights[d] > weights[largest] ) largest = d;
				sum += weights[d];
			}
			// Rounding must not leave the weights short of, or over, a whole.
			weights[largest] = (byte)(weights[largest] + 255 - sum);
			vertex.Bones = new( bones[0], bones[1], bones[2], bones[3] );
			vertex.Weights = new( weights[0], weights[1], weights[2], weights[3] );
		}
	}
}
