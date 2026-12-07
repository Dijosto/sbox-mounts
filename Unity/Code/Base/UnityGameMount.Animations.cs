using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;
using Matrix4x4 = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	// A scale of nothing can't be divided out of the bones below it.
	const float SmallestScale = 0.0001f;

	/// <summary>
	/// The names of the clips an animator plays from the start, by its controller's state machine, with each one's speed
	/// and how many of its lengths it plays before the next (infinity for the last, which plays on). Null when the
	/// animator has no state machine to go by. Each clip also says whether it loops; after the last, the steps go round
	/// again from <c>RepeatFrom</c> (-1: the last plays on).
	/// </summary>
	internal static (List<(string Clip, float Speed, float ExitTime, bool Loops)> Steps, int RepeatFrom) Opening( UnityAsset animator )
	{
		if ( animator.ClassId != ClassId.Animator ) return default;
		var controller = animator.Resolve( animator.Read().Pointer( "m_Controller" ) );
		var replaced = new Dictionary<UnityAsset, UnityAsset>();
		if ( controller.ClassId == ClassId.AnimatorOverrideController )
		{
			var overrides = controller.Read();
			foreach ( UnityStruct swap in overrides.Array( "m_Clips" ) )
			{
				var replacement = controller.Resolve( swap.Pointer( "m_OverrideClip" ) );
				if ( replacement.ClassId == ClassId.AnimationClip ) replaced[controller.Resolve( swap.Pointer( "m_OriginalClip" ) )] = replacement;
			}
			controller = controller.Resolve( overrides.Pointer( "m_Controller" ) );
		}
		if ( controller.ClassId != ClassId.AnimatorController ) return default;

		var data = controller.Read();
		var machine = UnityStateMachine.Read( data );
		if ( machine is null ) return default;

		// The states name clips by their place in the controller's list.
		var clips = data.Array( "m_AnimationClips" ).Select( c =>
		{
			var clip = controller.Resolve( ((UnityStruct)c).AsPointer() );
			return replaced.GetValueOrDefault( clip, clip );
		} ).ToArray();
		var opening = new List<(string, float, float, bool)>();
		var (steps, repeat) = machine.Opening();
		foreach ( var step in steps )
		{
			if ( step.Clip < 0 || step.Clip >= clips.Length || clips[step.Clip].ClassId != ClassId.AnimationClip ) return default;
			var clip = clips[step.Clip].Read();
			opening.Add( (clip.String( "m_Name" ), step.Speed, step.ExitTime, clip.Struct( "m_MuscleClip" )?.Bool( "m_LoopTime" ) ?? false) );
		}
		return opening.Count > 0 ? (opening, repeat) : default;
	}

	/// <summary>
	/// What each trigger of an animator's controller plays, in any of its layers: the clips in turn, the last
	/// playing on. A game sets a trigger by name, and the controller goes to the state the trigger leads to.
	/// </summary>
	internal static Dictionary<string, string[]> Triggers( UnityAsset animator )
	{
		var triggers = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		if ( animator.ClassId != ClassId.Animator ) return triggers;
		var controller = animator.Resolve( animator.Read().Pointer( "m_Controller" ) );
		var replaced = new Dictionary<UnityAsset, UnityAsset>();
		if ( controller.ClassId == ClassId.AnimatorOverrideController )
		{
			var overrides = controller.Read();
			foreach ( UnityStruct swap in overrides.Array( "m_Clips" ) )
			{
				var replacement = controller.Resolve( swap.Pointer( "m_OverrideClip" ) );
				if ( replacement.ClassId == ClassId.AnimationClip ) replaced[controller.Resolve( swap.Pointer( "m_OriginalClip" ) )] = replacement;
			}
			controller = controller.Resolve( overrides.Pointer( "m_Controller" ) );
		}
		if ( controller.ClassId != ClassId.AnimatorController ) return triggers;

		var data = controller.Read();
		var names = UnityStateMachine.Names( data );
		var clips = data.Array( "m_AnimationClips" ).Select( c =>
		{
			var clip = controller.Resolve( ((UnityStruct)c).AsPointer() );
			clip = replaced.GetValueOrDefault( clip, clip );
			return clip.ClassId == ClassId.AnimationClip ? clip.Read().String( "m_Name" ) : null;
		} ).ToArray();
		for ( int layer = 0; layer < UnityStateMachine.Layers( data ); layer++ )
		{
			if ( UnityStateMachine.Read( data, layer ) is not { } machine ) continue;
			foreach ( var (hash, state) in machine.Started() )
			{
				if ( !names.TryGetValue( hash, out var name ) || triggers.ContainsKey( name ) ) continue;
				var played = machine.From( state ).Steps.Where( step => step.Clip >= 0 && step.Clip < clips.Length && clips[step.Clip] is not null ).Select( step => clips[step.Clip] ).ToArray();
				if ( played.Length > 0 ) triggers[name] = played;
			}
		}
		return triggers;
	}

	/// <summary>
	/// The clips an animator's controller, or an animation component, can play.
	/// </summary>
	static List<UnityAsset> FindClips( UnityAsset component )
	{
		var clips = new List<UnityAsset>();
		var data = component.Read();
		if ( component.ClassId == ClassId.Animation )
		{
			foreach ( UnityStruct clip in data.Array( "m_Animations" ) ) Add( component.Resolve( clip.AsPointer() ) );
			Add( component.Resolve( data.Pointer( "m_Animation" ) ) );
			return clips;
		}

		var controller = component.Resolve( data.Pointer( "m_Controller" ) );
		var replaced = new Dictionary<UnityAsset, UnityAsset>();
		if ( controller.ClassId == ClassId.AnimatorOverrideController )
		{
			// An override controller plays another controller with some of its clips swapped.
			var overrides = controller.Read();
			foreach ( UnityStruct swap in overrides.Array( "m_Clips" ) )
			{
				var replacement = controller.Resolve( swap.Pointer( "m_OverrideClip" ) );
				if ( replacement.ClassId == ClassId.AnimationClip ) replaced[controller.Resolve( swap.Pointer( "m_OriginalClip" ) )] = replacement;
			}
			controller = controller.Resolve( overrides.Pointer( "m_Controller" ) );
		}
		if ( controller.ClassId != ClassId.AnimatorController ) return clips;
		foreach ( UnityStruct clip in controller.Read().Array( "m_AnimationClips" ) )
		{
			var original = controller.Resolve( clip.AsPointer() );
			Add( replaced.GetValueOrDefault( original, original ) );
		}
		return clips;

		void Add( UnityAsset clip )
		{
			if ( clip.ClassId == ClassId.AnimationClip && !clips.Contains( clip ) ) clips.Add( clip );
		}
	}

	/// <summary>
	/// The clips a script's own fields point at.
	/// </summary>
	static void FindClips( UnityAsset script, object value, List<UnityAsset> clips, int depth )
	{
		const int deepest = 6;
		if ( depth > deepest ) return;
		if ( value is object[] items )
		{
			foreach ( var item in items ) FindClips( script, item, clips, depth + 1 );
			return;
		}
		if ( value is not UnityStruct fields ) return;
		if ( fields.Count == 2 && fields.ContainsKey( "m_FileID" ) && fields.ContainsKey( "m_PathID" ) )
		{
			var clip = script.Resolve( fields.AsPointer() );
			if ( clip.ClassId == ClassId.AnimationClip && !clips.Contains( clip ) ) clips.Add( clip );
			return;
		}
		foreach ( var field in fields.Values ) FindClips( script, field, clips, depth + 1 );
	}

	sealed partial class ModelWriter
	{
		/// <summary>
		/// Adds the clips of every animator in the hierarchy as animations of the model.
		/// </summary>
		void AddAnimations( ModelBuilder builder, UnityHierarchy hierarchy, Dictionary<int, int> bones, bool[] included )
		{
			foreach ( var (clip, targets) in allClips ) AddAnimation( builder, hierarchy, bones, targets, clip );
		}

		/// <summary>
		/// The clips of every animator in the hierarchy, each once, with the objects it plays them on by the
		/// checksums of their paths.
		/// </summary>
		internal static List<(UnityAnimation Clip, Dictionary<uint, int> Targets)> AllClips( UnityHierarchy hierarchy, bool[] included )
		{
			var nodes = hierarchy.Nodes;
			var added = new HashSet<UnityAsset>();
			var found = new List<(UnityAnimation, Dictionary<uint, int>)>();
			foreach ( var node in nodes )
			{
				if ( included is not null && !included[node.Index] ) continue;
				foreach ( var component in node.Components )
				{
					if ( component.ClassId is not (ClassId.Animator or ClassId.Animation) ) continue;
					var clips = FindClips( component );
					if ( clips.Count == 0 )
					{
						// An animator with no controller is played by a script beside it, which holds the clips.
						foreach ( var script in node.Components )
						{
							if ( script.ClassId == ClassId.MonoBehaviour ) FindClips( script, script.Read(), clips, 0 );
						}
					}
					if ( clips.Count == 0 ) continue;

					var read = new List<UnityAnimation>();
					foreach ( var clip in clips )
					{
						if ( added.Add( clip ) ) read.Add( UnityAnimation.Read( clip ) );
					}
					if ( read.Count == 0 ) continue;

					// A script can play its clips on an object below it: the first whose paths the clips know.
					var targets = Targets( nodes, node.Index );
					for ( int below = node.Index + 1; below < nodes.Count && !Moves( read[0], targets ); below++ )
					{
						if ( !IsBelow( nodes, below, node.Index ) ) break;
						targets = Targets( nodes, below );
					}
					foreach ( var clip in read ) found.Add( (clip, targets) );
				}
			}
			return found;
		}

		/// <summary>
		/// The objects below one, by the checksum of their path from it, which is how clips know them.
		/// </summary>
		static Dictionary<uint, int> Targets( List<UnityHierarchy.Node> nodes, int root )
		{
			var paths = new Dictionary<int, string> { [root] = "" };
			var targets = new Dictionary<uint, int> { [UnityAnimation.PathHash( "" )] = root };
			for ( int i = root + 1; i < nodes.Count && paths.TryGetValue( nodes[i].Parent, out var parent ); i++ )
			{
				var path = paths[i] = parent.Length == 0 ? nodes[i].Name : $"{parent}/{nodes[i].Name}";
				targets.TryAdd( UnityAnimation.PathHash( path ), i );
			}
			return targets;
		}

		static bool Moves( UnityAnimation clip, Dictionary<uint, int> targets )
		{
			foreach ( var track in clip.Tracks )
			{
				if ( targets.ContainsKey( track.Path ) ) return true;
			}
			return clip.Tracks.Length == 0;
		}

		static bool IsBelow( List<UnityHierarchy.Node> nodes, int node, int root )
		{
			for ( int at = nodes[node].Parent; at >= 0; at = nodes[at].Parent )
			{
				if ( at == root ) return true;
			}
			return false;
		}

		void AddAnimation( ModelBuilder builder, UnityHierarchy hierarchy, Dictionary<int, int> bones, Dictionary<uint, int> targets, UnityAnimation clip )
		{
			// The bones in the order they were added: parents first.
			var order = new int[bones.Count];
			foreach ( var (node, bone) in bones ) order[bone] = node;
			// A clip that moves none of the model's bones has nothing to show, unless it switches parts on and off.
			bool switches = switchClips.Any( c => c.Clip == clip );
			var frames = Sample( Host, hierarchy, order, targets, clip, switches );
			if ( frames is null ) return;

			// The two bones that mark the corners of what the model draws stay where they rest.
			var animation = builder.AddAnimation( clip.Name, clip.FrameRate ).WithLooping( clip.Loops );
			foreach ( var placed in frames )
			{
				var frame = new Transform[order.Length + corners.Length];
				placed.CopyTo( frame, 0 );
				corners.CopyTo( frame, order.Length );
				animation.AddFrame( frame );
			}
		}

		/// <summary>
		/// A clip's frames for some of a hierarchy's objects, parents first: each one placed within the one above it,
		/// or within what holds them all if it is the first, sized against how big it rests. Null if the clip moves none.
		/// </summary>
		internal static List<Transform[]> Sample( UnityGameMount Host, UnityHierarchy hierarchy, int[] order, Dictionary<uint, int> targets, UnityAnimation clip, bool evenStill = false )
		{
			var nodes = hierarchy.Nodes;
			var included = new HashSet<int>( order );
			var tracks = new List<(int Node, UnityAnimation.Track Track)>();
			foreach ( var track in clip.Tracks )
			{
				if ( track.Property != UnityAnimation.Property.Active && targets.TryGetValue( track.Path, out int node ) && included.Contains( node ) ) tracks.Add( (node, track) );
			}
			if ( tracks.Count == 0 && !evenStill ) return null;

			var positions = new System.Numerics.Vector3[nodes.Count];
			var rotations = new Quaternion[nodes.Count];
			var scales = new System.Numerics.Vector3[nodes.Count];
			var worlds = new Matrix4x4[nodes.Count];
			var worldRotations = new Quaternion[nodes.Count];
			var worldScales = new System.Numerics.Vector3[nodes.Count];
			var restScales = new System.Numerics.Vector3[nodes.Count];
			var restWorlds = new Matrix4x4[nodes.Count];
			var restRotations = new Quaternion[nodes.Count];
			foreach ( int node in order )
			{
				int parent = nodes[node].Parent;
				restScales[node] = parent < 0 ? nodes[node].Scale : restScales[parent] * nodes[node].Scale;
			}

			// An object above the first is where it rests: the clip's paths may reach past what is sampled.
			bool Sampled( int node ) => node >= 0 && included.Contains( node );

			var enginePositions = new Vector3[nodes.Count];
			var engineRotations = new Rotation[nodes.Count];
			var engineScales = new Vector3[nodes.Count];
			var frames = new List<Transform[]>( clip.FrameCount );
			for ( int f = 0; f < clip.FrameCount; f++ )
			{
				foreach ( int node in order )
				{
					positions[node] = nodes[node].Position;
					rotations[node] = nodes[node].Rotation;
					scales[node] = nodes[node].Scale;
				}

				var values = clip.Frame( f );
				foreach ( var (node, track) in tracks )
				{
					var value = values.Slice( track.Curve, track.Property == UnityAnimation.Property.Rotation ? 4 : 3 );
					switch ( track.Property )
					{
						case UnityAnimation.Property.Position: positions[node] = new( value[0], value[1], value[2] ); break;
						case UnityAnimation.Property.Scale: scales[node] = new( value[0], value[1], value[2] ); break;
						case UnityAnimation.Property.Rotation:
							var rotation = new Quaternion( value[0], value[1], value[2], value[3] );
							if ( rotation.LengthSquared() > 0 ) rotations[node] = Quaternion.Normalize( rotation );
							break;
						case UnityAnimation.Property.Euler: rotations[node] = FromEuler( value, track.RotationOrder ); break;
					}
				}

				var frame = new Transform[order.Length];
				for ( int bone = 0; bone < order.Length; bone++ )
				{
					int node = order[bone], parent = nodes[node].Parent;
					var local = Matrix4x4.CreateScale( scales[node] ) * Matrix4x4.CreateFromQuaternion( rotations[node] ) * Matrix4x4.CreateTranslation( positions[node] );
					if ( !Sampled( parent ) && parent >= 0 )
					{
						// Carried by an object left out, as it rests.
						worlds[node] = local * nodes[parent].World;
						worldRotations[node] = Quaternion.Normalize( nodes[parent].WorldRotation * rotations[node] );
						worldScales[node] = restScales[node] / nodes[node].Scale * scales[node];
					}
					else
					{
						worlds[node] = parent < 0 ? local : local * worlds[parent];
						worldRotations[node] = parent < 0 ? rotations[node] : Quaternion.Normalize( worldRotations[parent] * rotations[node] );
						worldScales[node] = parent < 0 ? scales[node] : worldScales[parent] * scales[node];
					}

					// The meshes were built at the hierarchy's resting size, so a bone's scale is its size against that.
					var grown = Grown( worldScales[node], restScales[node] );
					enginePositions[node] = Host.ToEngine( worlds[node].Translation );
					engineRotations[node] = ToEngine( worldRotations[node] );
					engineScales[node] = new Vector3( grown.Z, grown.X, grown.Y );

					// A frame places each bone within its parent.
					if ( !Sampled( parent ) )
					{
						frame[bone] = new Transform( enginePositions[node], engineRotations[node] ) { Scale = engineScales[node] };
						continue;
					}
					var inverse = engineRotations[parent].Inverse;
					frame[bone] = new Transform( inverse * (enginePositions[node] - enginePositions[parent]) / engineScales[parent], inverse * engineRotations[node] )
					{
						Scale = engineScales[node] / engineScales[parent]
					};
				}
				frames.Add( frame );
			}
			return frames;
		}

		/// <summary>
		/// The clip a prefab's first animator plays first, with its objects by the checksums of their paths, as a
		/// model of it would play it. Null if it has none.
		/// </summary>
		internal static (UnityAnimation Clip, Dictionary<uint, int> Targets)? FirstClip( UnityHierarchy hierarchy )
		{
			var nodes = hierarchy.Nodes;
			foreach ( var node in nodes )
			{
				foreach ( var component in node.Components )
				{
					if ( component.ClassId is not (ClassId.Animator or ClassId.Animation) ) continue;
					var clips = FindClips( component );
					if ( clips.Count == 0 )
					{
						foreach ( var script in node.Components )
						{
							if ( script.ClassId == ClassId.MonoBehaviour ) FindClips( script, script.Read(), clips, 0 );
						}
					}
					if ( clips.Count == 0 ) continue;
					var clip = UnityAnimation.Read( clips[0] );
					var targets = Targets( nodes, node.Index );
					for ( int below = node.Index + 1; below < nodes.Count && !Moves( clip, targets ); below++ )
					{
						if ( !IsBelow( nodes, below, node.Index ) ) break;
						targets = Targets( nodes, below );
					}
					return (clip, targets);
				}
			}
			return null;
		}

		static System.Numerics.Vector3 Grown( System.Numerics.Vector3 scale, System.Numerics.Vector3 rest )
		{
			return new( Ratio( scale.X, rest.X ), Ratio( scale.Y, rest.Y ), Ratio( scale.Z, rest.Z ) );

			static float Ratio( float value, float rest ) => MathF.Max( MathF.Abs( rest ) < SmallestScale ? 1 : MathF.Abs( value / rest ), SmallestScale );
		}

		/// <summary>
		/// A rotation from angles in degrees about each axis, applied in one of Unity's six orders.
		/// </summary>
		static Quaternion FromEuler( ReadOnlySpan<float> degrees, int order )
		{
			var x = Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitX, degrees[0] * MathF.PI / 180 );
			var y = Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitY, degrees[1] * MathF.PI / 180 );
			var z = Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitZ, degrees[2] * MathF.PI / 180 );
			// Named by the axis turned first: the default turns about Z, then X, then Y.
			return order switch
			{
				0 => z * y * x,
				1 => y * z * x,
				2 => x * z * y,
				3 => z * x * y,
				5 => x * y * z,
				_ => y * x * z
			};
		}
	}
}
