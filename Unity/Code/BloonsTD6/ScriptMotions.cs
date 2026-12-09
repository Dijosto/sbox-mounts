using System;
using System.Collections.Generic;
using Unity.Base;
using Unity.Formats;

namespace Unity.BloonsTD6;

public sealed partial class BloonsTD6Mount
{
	// Turns a second, as a script gives them, in degrees.
	const float Turn = 360;

	/// <summary>
	/// Reads the game's own animator scripts: the propellers and wheels they spin, the parts they wobble, grow,
	/// move or flash, and the meshes and sprites they flip through.
	/// </summary>
	private protected override void ReadMotions( UnityHierarchy hierarchy, List<ScriptedMotion> motions )
	{
		foreach ( var node in hierarchy.Nodes )
		{
			foreach ( var component in node.Components )
			{
				if ( ScriptName( component ) is not { } name ) continue;
				var script = component.Read();
				if ( !script.Bool( "m_Enabled" ) ) continue;
				if ( Read( hierarchy, node, component, name, script ) is { } motion ) motions.Add( motion );
			}
		}
	}

	/// <summary>
	/// The states of a monkey's animation controller: the clip each state the game names by number plays.
	/// </summary>
	private protected override string[] ReadStates( UnityHierarchy hierarchy, bool[] included )
	{
		foreach ( var node in hierarchy.Nodes )
		{
			if ( included is not null && !included[node.Index] ) continue;
			foreach ( var component in node.Components )
			{
				if ( ScriptName( component ) != "MonkeyAnimationController" ) continue;
				// The game numbers them by their place in the list.
				var states = new List<string>();
				foreach ( var item in component.Read().Array( "animationStates" ) )
				{
					var clip = item is UnityStruct state ? component.Resolve( state.Pointer( "animationClip" ) ) : default;
					states.Add( clip.IsValid && clip.ClassId == ClassId.AnimationClip ? clip.Read().String( "m_Name" ) : "" );
				}
				if ( states.Count > 0 ) return [.. states];
			}
		}
		return [];
	}

	static ScriptedMotion Read( UnityHierarchy hierarchy, UnityHierarchy.Node node, UnityAsset component, string name, UnityStruct script )
	{
		switch ( name )
		{
			case "CustomRotationSimple":
				if ( !script.Bool( "isEnabled" ) ) return null;
				return new ScriptedMotion
				{
					Kind = UnityMotion.Kinds.Spin,
					Target = Target( hierarchy, node, component, script, "target" ),
					Axis = Numerics( script.Vec3( "rotationAxis" ) ),
					Degrees = script.Float( "speed" ) * Turn,
					LeastStart = script.Float( "minStartingOffset" ),
					MostStart = script.Float( "maxStartingOffset" )
				};

			case "RotateDisplayModel":
				return new ScriptedMotion
				{
					Kind = UnityMotion.Kinds.Spin,
					Target = node.Index,
					Axis = System.Numerics.Vector3.UnitY,
					Degrees = script.Float( "rotationsPerSecond" ) * Turn,
					LeastStart = script.Float( "startingRotation" ),
					MostStart = script.Float( "startingRotation" )
				};

			case "CustomRotationAnimator":
			{
				var motion = Animated( hierarchy, node, component, script, UnityMotion.Kinds.Turn );
				if ( motion is null ) return null;
				motion.Axis = script.Int( "axis" ) switch { 0 => System.Numerics.Vector3.UnitX, 1 => System.Numerics.Vector3.UnitY, _ => System.Numerics.Vector3.UnitZ };
				motion.Degrees = script.Float( "rotationsPerDuration" ) * Turn;
				motion.RandomStart = script.Bool( "randomizeAngle" );
				if ( script.Bool( "randomizeSpeed" ) && script.Struct( "randomSpeedMultiplierRange" ) is { } range )
				{
					motion.SlowestRate *= range.Float( "min" );
					motion.FastestRate *= range.Float( "max" );
				}
				return motion;
			}

			case "CustomScaleAnimator":
				return Animated( hierarchy, node, component, script, UnityMotion.Kinds.Scale );

			case "CustomMoveAnimator":
			{
				var motion = Animated( hierarchy, node, component, script, UnityMotion.Kinds.Move );
				if ( motion is null ) return null;
				motion.From = Numerics( script.Vec3( "startOffset" ) );
				motion.To = Numerics( script.Vec3( "endOffset" ) );
				return motion;
			}

			case "CustomRendererToggleAnimator":
			{
				var motion = Animated( hierarchy, node, component, script, UnityMotion.Kinds.Blink );
				if ( motion is null ) return null;
				var pointer = script.Pointer( "targetRenderer" );
				motion.Renderer = pointer.IsNull ? default : component.Resolve( pointer );
				return motion.Renderer.IsValid ? motion : null;
			}

			case "CustomColorAnimator":
			{
				var motion = Animated( hierarchy, node, component, script, UnityMotion.Kinds.Colour );
				if ( motion is null ) return null;
				motion.FirstColour = script.Rgba( "color1" );
				motion.LastColour = script.Rgba( "color2" );
				return motion;
			}

			case "ScrollTexture":
			{
				// The picture slides along one axis from min, going back to min past max; flipping mirrors the picture.
				float rate = script.Float( "rate" );
				bool across = script.Bool( "horizontal" );
				return new ScriptedMotion
				{
					Kind = UnityMotion.Kinds.Scroll,
					Target = node.Index,
					Renderer = node.Components.Find( c => c.ClassId is ClassId.MeshRenderer or ClassId.SkinnedMeshRenderer or ClassId.SpriteRenderer ),
					Scroll = across ? new( rate, 0 ) : new( 0, rate ),
					ScrollRange = new( script.Float( "min" ), script.Float( "max" ) ),
					ScrollFlip = new( script.Bool( "flipUVX" ) ? 1 : 0, script.Bool( "flipUVY" ) ? 1 : 0 )
				};
			}

			case "CustomMeshFrameAnimator":
				return Flipped( node, component, script, ClassId.MeshRenderer, "meshRenderer" );

			case "CustomSpriteFrameAnimator":
				return Flipped( node, component, script, ClassId.SpriteRenderer, "spriteRenderer" );
		}
		return null;
	}

	/// <summary>
	/// One of the scripts that play a curve over a time, once or over and over.
	/// </summary>
	static ScriptedMotion Animated( UnityHierarchy hierarchy, UnityHierarchy.Node node, UnityAsset component, UnityStruct script, UnityMotion.Kinds kind )
	{
		if ( !script.Bool( "isPlaying" ) ) return null;
		float speed = script.TryGetValue( "speedMultiplier", out _ ) ? script.Float( "speedMultiplier" ) : 1;
		return new ScriptedMotion
		{
			Kind = kind,
			Target = Target( hierarchy, node, component, script, "target" ),
			Curve = UnityCurve.Read( script.Struct( "curve" ) ),
			Duration = script.Float( "duration" ),
			Loop = script.Bool( "loop" ),
			End = script.Bool( "disableOnEnd" ) ? UnityMotion.Ends.Hide : UnityMotion.Ends.Stay,
			FastestRate = speed,
			SlowestRate = speed
		};
	}

	/// <summary>
	/// One of the scripts that show the meshes or sprites of a list one after another.
	/// </summary>
	static ScriptedMotion Flipped( UnityHierarchy.Node node, UnityAsset component, UnityStruct script, int drawer, string field )
	{
		if ( !script.Bool( "isPlaying" ) ) return null;
		var frames = new List<UnityAsset>();
		foreach ( var item in script.Array( "frames" ) )
		{
			if ( item is UnityStruct pointer && component.Resolve( pointer.AsPointer() ) is { IsValid: true } frame ) frames.Add( frame );
		}
		if ( frames.Count < 2 ) return null;

		// The renderer named, or the one beside the script.
		var named = script.Pointer( field );
		var renderer = named.IsNull ? default : component.Resolve( named );
		if ( !renderer.IsValid ) renderer = node.Components.Find( c => c.ClassId == drawer );
		return new ScriptedMotion
		{
			Kind = UnityMotion.Kinds.Frames,
			Target = node.Index,
			Renderer = renderer,
			Frames = [.. frames],
			Rate = script.Float( "fps" ),
			Loop = script.Bool( "loop" ),
			RandomStart = script.Bool( "randomStartFrame" ),
			RandomFrames = script.Bool( "randomizeFrames" ),
			End = script.Int( "endLoopBehaviour" ) switch { 1 => UnityMotion.Ends.Hide, 2 => UnityMotion.Ends.Restart, _ => UnityMotion.Ends.Stay }
		};
	}

	/// <summary>
	/// The object a script moves: the one it names, or its own.
	/// </summary>
	static int Target( UnityHierarchy hierarchy, UnityHierarchy.Node node, UnityAsset component, UnityStruct script, string field )
	{
		var pointer = script.Pointer( field );
		if ( pointer.IsNull ) return node.Index;
		var target = component.Resolve( pointer );
		if ( !target.IsValid ) return -1;
		int index = hierarchy.IndexOf( target );
		if ( index >= 0 ) return index;
		// A script can name an object's renderer or its game object instead of where it is.
		foreach ( var other in hierarchy.Nodes )
		{
			if ( other.GameObject.Equals( target ) || other.Components.Contains( target ) ) return other.Index;
		}
		return -1;
	}

	static System.Numerics.Vector3 Numerics( Vector3 v ) => new( v.x, v.y, v.z );
}
