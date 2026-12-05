using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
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

		public override string Title => title;

		protected override void BuildScene()
		{
			Read();
			if ( ModelWriter.DrawsSomething( hierarchy, still ) ) Place( "World", World );
			foreach ( var (id, included) in animated )
			{
				if ( ModelWriter.DrawsSomething( hierarchy, included ) ) Place( hierarchy.Nodes[Array.IndexOf( included, true )].Name, id.ToString() );
			}
		}

		void Place( string name, string model )
		{
			var loaded = Model.Load( $"{Path}/{model}.vmdl" );
			if ( loaded is null || loaded.IsError ) return;

			// The models are built where the scene has their objects.
			var placed = new GameObject( true, name );
			if ( loaded.BoneCount == 0 )
			{
				placed.AddComponent<ModelRenderer>().Model = loaded;
				return;
			}
			var renderer = placed.AddComponent<SkinnedModelRenderer>();
			renderer.Model = loaded;
			if ( loaded.AnimationCount == 0 ) return;
			renderer.UseAnimGraph = false;
			renderer.Sequence.Name = loaded.GetAnimationName( 0 );
			renderer.Sequence.Looping = true;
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
			Read();
			if ( id == 0 ) return new ModelWriter( Host ).Write( name, hierarchy, still, animate: false );
			return animated.TryGetValue( id, out var included ) ? new ModelWriter( Host ).Write( name, hierarchy, included ) : null;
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

				// Objects are listed parents first, so each one's parent is already sorted.
				var owners = new bool[nodes.Count][];
				foreach ( var node in nodes )
				{
					var owner = node.Parent >= 0 ? owners[node.Parent] : null;
					if ( owner is null && node.Components.Exists( c => c.ClassId is ClassId.Animator or ClassId.Animation ) )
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
