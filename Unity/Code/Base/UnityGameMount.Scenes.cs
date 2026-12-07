using Sandbox;
using Unity.Base;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	/// <summary>
	/// Lists the scenes of a bundle that draw something: its paths name them in the order it holds their files.
	/// </summary>
	void RegisterScenes( MountContext context, HashSet<string> registered, UnityFile bundle, object[] paths )
	{
		var levels = content.SceneFiles( bundle );
		for ( int i = 0; i < paths.Length && i < levels.Count; i++ )
		{
			var level = levels[i];
			var path = ((UnityStruct)paths[i]).String( "first" );
			if ( level is null || !DrawsSomething( level ) || !registered.Add( $"{ResourceType.Scene}:{path}" ) ) continue;
			context.Add( ResourceType.Scene, path, new UnitySceneLoader( level, System.IO.Path.GetFileNameWithoutExtension( path ) ) );
		}
	}

	static bool DrawsSomething( UnityFile level )
	{
		// A scene whose objects are mostly laid out as interface is a menu, not a place.
		int renderers = 0, transforms = 0, rectTransforms = 0;
		foreach ( var info in level.Data.Objects )
		{
			if ( info.ClassId is ClassId.MeshRenderer or ClassId.SkinnedMeshRenderer or ClassId.SpriteRenderer ) renderers++;
			else if ( info.ClassId == ClassId.Transform ) transforms++;
			else if ( info.ClassId == ClassId.RectTransform ) rectTransforms++;
		}
		return renderers > 0 && transforms >= rectTransforms;
	}

	/// <summary>
	/// A Unity scene. What stands still is drawn as one model, and each animated object as a model of its own,
	/// playing the first of its clips. The models are resources below the scene's path, made when asked for.
	/// </summary>
	sealed class UnitySceneLoader( UnityFile level, string title ) : SceneLoader<UnityGameMount>
	{
		const string World = "world";

		readonly object gate = new();
		UnityHierarchy hierarchy;
		bool[] still;
		Dictionary<long, bool[]> animated;
		Vector3? footing;

		// The writers of the models made while the scene is being built, for finding footing on one of them.
		readonly Dictionary<long, ModelWriter> writers = [];

		public override string Title => title;

		protected override void BuildScene()
		{
			Read();
			var placed = new List<(long Id, ModelRenderer Renderer)>();
			if ( ModelWriter.DrawsSomething( hierarchy, still ) && Place( "World", World ) is { } world ) placed.Add( (0, world) );
			foreach ( var (id, included) in animated )
			{
				if ( !ModelWriter.DrawsSomething( hierarchy, included ) ) continue;
				int top = Array.IndexOf( included, true );
				if ( Place( hierarchy.Nodes[top].Name, id.ToString(), top ) is { } prop ) placed.Add( (id, prop) );
			}
			if ( placed.Count == 0 ) return;

			// Everything is solid where it rests: a map's terrain can be animated too. The scene is framed on what
			// stands still, unless something animated covers far more ground, as terrain that changes does. An
			// animation can also carry its object far off, which says nothing of where the scene is.
			const float farOff = 8192, farMore = 10;
			static float Footprint( ModelRenderer renderer )
			{
				var size = renderer.Model.Bounds.Size;
				return size.x > farOff || size.y > farOff ? 0 : size.x * size.y;
			}
			var widest = placed[0].Renderer;
			var solid = new ModelWriter( Host );
			foreach ( var (id, renderer) in placed )
			{
				renderer.GameObject.AddComponent<ModelCollider>().Model = renderer.Model;
				if ( Footprint( renderer ) > Footprint( widest ) ) widest = renderer;
				if ( footing is not null ) continue;

				// A model may have been made before this scene was opened: its geometry is read again.
				ModelWriter writer;
				lock ( gate ) writers.TryGetValue( id, out writer );
				if ( writer is null ) Write( $"{Path}/footing", id, out writer );
				if ( writer is not null ) solid.AddSolid( writer );
			}
			var frame = placed[0].Id == 0 && Footprint( placed[0].Renderer ) * farMore >= Footprint( widest ) ? placed[0].Renderer : widest;
			AddViewpoints( frame.Model.Bounds, solid );
			Host.FurnishScene( hierarchy );
			lock ( gate ) writers.Clear();
		}

		ModelRenderer Place( string name, string model, int top = -1 )
		{
			var loaded = Model.Load( $"{Path}/{model}.vmdl" );
			if ( loaded is null || loaded.IsError ) return null;

			// The models are built where the scene has their objects.
			var placed = new GameObject( true, name );
			if ( loaded.BoneCount == 0 )
			{
				var still = placed.AddComponent<ModelRenderer>();
				still.Model = loaded;
				return still;
			}
			var renderer = placed.AddComponent<SkinnedModelRenderer>();
			renderer.Model = loaded;
			UnityMotionPlayer.Follow( renderer );
			if ( loaded.AnimationCount == 0 ) return renderer;
			renderer.UseAnimGraph = false;
			if ( top >= 0 && Sequence( renderer, loaded, top ) ) return renderer;
			renderer.Sequence.Name = loaded.GetAnimationName( 0 );
			renderer.Sequence.Looping = true;
			return renderer;
		}

		/// <summary>
		/// Plays what the object's animator plays from the start, by its state machine: a map's intro once, then the pose
		/// it ends in, rather than the first clip over and over. False when its animator has no such sequence.
		/// </summary>
		bool Sequence( SkinnedModelRenderer renderer, Model model, int top )
		{
			var animator = hierarchy.Nodes[top].Components.FirstOrDefault( c => c.ClassId == ClassId.Animator );
			if ( animator.ClassId != ClassId.Animator ) return false;
			var (opening, repeat) = Opening( animator );
			if ( opening is null ) return false;

			var names = new HashSet<string>();
			for ( int i = 0; i < model.AnimationCount; i++ ) names.Add( model.GetAnimationName( i ) );
			if ( !opening.TrueForAll( s => names.Contains( s.Clip ) ) ) return false;

			var sequence = renderer.GameObject.AddComponent<UnityClipSequence>();
			sequence.Renderer = renderer;
			foreach ( var (clip, speed, exit, loops) in opening )
			{
				sequence.Clips.Add( clip );
				sequence.Speeds.Add( speed );
				sequence.ExitTimes.Add( float.IsFinite( exit ) ? exit : 1 );
				sequence.Loops.Add( loops );
			}
			sequence.RepeatFrom = repeat;
			renderer.Sequence.Name = opening[0].Clip;
			renderer.Sequence.Looping = false;
			return true;
		}

		/// <summary>
		/// Where a player starts, on footing found near the middle of the scene, and where the scene's
		/// preview is taken from: straight above, high enough to see all of it, with Unity's forward at the top.
		/// </summary>
		void AddViewpoints( BBox bounds, ModelWriter solid )
		{
			var middle = bounds.Center.WithZ( Math.Clamp( 0, bounds.Mins.z, bounds.Maxs.z ) );
			if ( footing is null && solid.TryFindFooting( middle, bounds, out var found ) ) footing = found;
			new GameObject( true, "Spawn Point" ) { WorldPosition = (footing ?? middle) + Vector3.Up * 8 }.AddComponent<SpawnPoint>();

			// The preview is as wide as it is high above the ground, and nine sixteenths of that tall.
			float height = MathF.Max( bounds.Size.y / 2, bounds.Size.x / 2 * 16 / 9 );
			height = MathF.Max( height, bounds.Maxs.z - middle.z + 16 );
			var preview = new GameObject( true, "Preview" ) { WorldPosition = middle + Vector3.Up * height, WorldRotation = new Angles( 90, 0, 0 ) };
			preview.Tags.Add( "map_preview" );
		}

		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			type = ResourceType.Model;
			const string extension = ".vmdl";
			if ( !name.EndsWith( extension, StringComparison.OrdinalIgnoreCase ) ) return null;
			var model = name[..^extension.Length];
			if ( model == World ) return new SceneModelLoader( this, 0 );
			return long.TryParse( model, out long id ) && id != 0 ? new SceneModelLoader( this, id ) : null;
		}

		/// <summary>
		/// Makes the model of the scene's still objects, or of the animated object with the given id.
		/// </summary>
		public Model Write( string name, long id )
		{
			var model = Write( name, id, out var writer );
			if ( model is not null )
			{
				lock ( gate ) writers[id] = writer;
			}
			return model;
		}

		Model Write( string name, long id, out ModelWriter writer )
		{
			Read();
			writer = new ModelWriter( Host );
			if ( id == 0 ) return writer.Write( name, hierarchy, still, animate: false, solid: true );
			return animated.TryGetValue( id, out var included ) ? writer.Write( name, hierarchy, included, solid: true ) : null;
		}

		/// <summary>
		/// Reads the scene's objects, and sorts them into those under an animator and the rest.
		/// </summary>
		void Read()
		{
			lock ( gate )
			{
				if ( hierarchy is not null ) return;
				var read = UnityHierarchy.FromScene( level );
				var nodes = read.Nodes;
				still = new bool[nodes.Count];
				animated = [];

				// An object one of the game's scripts moves is animated as well.
				var motions = new List<ScriptedMotion>();
				Host.ReadMotions( read, motions );
				var moved = new HashSet<int>();
				foreach ( var motion in motions ) if ( motion.Target >= 0 ) moved.Add( motion.Target );

				// Objects are listed parents first, so each one's parent is already sorted.
				var owners = new bool[nodes.Count][];
				foreach ( var node in nodes )
				{
					var owner = node.Parent >= 0 ? owners[node.Parent] : null;
					if ( owner is null && (moved.Contains( node.Index ) || node.Components.Exists( c => c.ClassId is ClassId.Animator or ClassId.Animation )) )
						animated[node.GameObject.PathId] = owner = new bool[nodes.Count];
					owners[node.Index] = owner;
					(owner ?? still)[node.Index] = true;
				}
				hierarchy = read;
			}
		}

		protected override void OnSceneUnloaded()
		{
			lock ( gate ) hierarchy = null;
		}
	}

	sealed class SceneModelLoader( UnitySceneLoader scene, long id ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load() => scene.Write( Path, id );
	}
}
