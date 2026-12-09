using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Formats;

namespace Unity.Base;

/// <summary>
/// A game built with Unity, mounted from the asset bundles it ships.
/// </summary>
public abstract partial class UnityGameMount : BaseGameMount
{
	BaseFileSystem files;
	readonly UnityContent content = new();
	readonly HashSet<string> registered = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The folder holding the game's asset bundles, relative to its install directory.
	/// </summary>
	protected abstract string BundleFolder { get; }

	/// <summary>
	/// How many inches one of the game's units covers.
	/// </summary>
	protected virtual float UnitsToInches => 39.37f;

	protected override void Initialize( InitializeContext context )
	{
		if ( context.IsAppInstalled( SteamAppId.Value ) ) files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = files is not null;
	}

	protected override Task Mount( MountContext context )
	{
		lock ( live ) live[Ident] = this;
		foreach ( var name in files.FindFile( BundleFolder, "*.bundle" ) )
		{
			var path = $"{BundleFolder}/{name}";
			content.AddBundle( () => files.OpenRead( path ) );
		}

		registered.Clear();
		prefabs.Clear();
		foreach ( var file in content.Files )
		{
			foreach ( var info in file.Data.Objects )
			{
				if ( info.ClassId != ClassId.AssetBundle ) continue;
				var bundle = file.Data.Read( info );
				if ( bundle.Bool( "m_IsStreamedSceneAssetBundle" ) )
				{
					RegisterScenes( context, registered, file, bundle.Array( "m_Container" ) );
					continue;
				}

				var preload = bundle.Array( "m_PreloadTable" );
				foreach ( UnityStruct entry in bundle.Array( "m_Container" ) )
				{
					var listed = entry.Struct( "second" );
					var asset = file.Resolve( listed.Pointer( "asset" ) );
					var path = entry.String( "first" );
					Listed( path, asset );
					if ( asset.ClassId == ClassId.GameObject )
					{
						// Interface prefabs draw no mesh or sprite, and nor do effects made of particles alone: there is
						// no model to make of them. A prefab with particle systems is an effect, model or no.
						var (drawn, particles) = Loads( file, asset, preload, listed.Int( "preloadIndex" ), listed.Int( "preloadSize" ) );
						if ( (!drawn && !particles) || IsInterface( asset ) ) continue;
						prefabs.TryAdd( path, (path, asset) );
						if ( particles && registered.Add( $"{ResourceType.PrefabFile}:{path}" ) ) context.Add( ResourceType.PrefabFile, path, new EffectLoader( path ) );
						if ( !drawn ) continue;
					}
					Register( context, registered, path, asset );
				}
			}
		}

		MountEntities( context );
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>
	/// Whether a path the game lists an asset by is one of the mount's models.
	/// </summary>
	private protected bool IsModel( string path ) => registered.Contains( $"{ResourceType.Model}:{path}" );

	/// <summary>
	/// Whether a path is that of a prefab the mount can make an effect of.
	/// </summary>
	private protected bool IsEffect( string path ) => prefabs.ContainsKey( path );

	/// <summary>
	/// Reads a whole file of the game's install, or null if it has none by that path.
	/// </summary>
	private protected byte[] ReadGameFile( string path ) => files.FileExists( path ) ? files.ReadAllBytes( path ).ToArray() : null;

	/// <summary>
	/// Told of each asset the game lists by a path, for a game that keeps data of its own among them.
	/// </summary>
	private protected virtual void Listed( string path, UnityAsset asset ) { }

	/// <summary>
	/// The script objects whose script has a field of a name, read, with the file each is in: for data a game
	/// keeps in a script object that no path lists.
	/// </summary>
	private protected IEnumerable<(UnityFile File, UnityStruct Data)> ScriptsWith( string field )
	{
		foreach ( var file in content.Files )
		{
			foreach ( var info in file.Data.Objects )
			{
				if ( info.ClassId != ClassId.MonoBehaviour || System.Array.FindIndex( file.Data.TypeOf( info ).Children, c => c.Name == field ) < 0 ) continue;
				yield return (file, file.Data.Read( info ));
			}
		}
	}

	Dictionary<string, UnityAsset> spritesNamed;

	/// <summary>
	/// The sprite of a name, for a game whose interface names its sprites: the first of that name.
	/// The names are read once, when one is first asked for.
	/// </summary>
	internal UnityAsset SpriteNamed( string name )
	{
		lock ( sprites )
		{
			if ( spritesNamed is null )
			{
				spritesNamed = [];
				foreach ( var file in content.Files )
				{
					foreach ( var info in file.Data.Objects )
					{
						if ( info.ClassId == ClassId.Sprite && file.Data.Read( info ).String( "m_Name" ) is { Length: > 0 } named ) spritesNamed.TryAdd( named, file.Asset( info.PathId ) );
					}
				}
			}
			return name is not null && spritesNamed.TryGetValue( name, out var sprite ) ? sprite : default;
		}
	}

	/// <summary>
	/// Lists what a game adds to its assets: the things of its own that can be placed in a scene.
	/// </summary>
	/// <summary>
	/// The fields of the game's scripts that name a renderer the script keeps hidden, showing it only for a
	/// moment: eyelids, say, that are there to blink. A model leaves these out.
	/// </summary>
	private protected virtual string[] ShownBriefly => [];

	/// <summary>
	/// Whether the game starts every particle system of a prefab it shows as a model, not only those that play on
	/// awake: one whose code plays them all when it makes the object.
	/// </summary>
	private protected virtual bool PlaysAllShown => false;

	/// <summary>
	/// Adds the motions the game's scripts give the objects of a hierarchy: spinning, bobbing, swapping a mesh
	/// for the next. A model plays them on its bones.
	/// </summary>
	private protected virtual void ReadMotions( UnityHierarchy hierarchy, List<ScriptedMotion> motions ) { }

	/// <summary>
	/// The clips a game's own script plays by number, by the objects of a hierarchy the model takes in: each number's
	/// clip by name, empty where a number plays none. Empty when no script names them.
	/// </summary>
	private protected virtual string[] ReadStates( UnityHierarchy hierarchy, bool[] included ) => [];

	private protected virtual void MountEntities( MountContext context ) { }

	/// <summary>
	/// Adds to a scene being built what its objects' scripts stand for in the game.
	/// </summary>
	private protected virtual void FurnishScene( UnityHierarchy hierarchy ) { }

	/// <summary>
	/// The name of the class a script component is an instance of.
	/// </summary>
	private protected static string ScriptName( UnityAsset component )
	{
		if ( component.ClassId != ClassId.MonoBehaviour ) return null;
		var script = component.Resolve( component.Read().Pointer( "m_Script" ) );
		return script.IsValid ? script.Read().String( "m_ClassName" ) : null;
	}

	/// <summary>
	/// Whether the objects a bundle loads along with an asset include anything a model is built from, and
	/// whether they include a particle system.
	/// </summary>
	static (bool Drawn, bool Particles) Loads( UnityFile file, UnityAsset prefab, object[] preload, int first, int count )
	{
		// Something that draws a mesh or a sprite draws nothing without one: many of the game's prefabs are given
		// theirs as it runs.
		bool meshed = false, mesh = false, sprited = false, sprite = false, particles = false;
		List<UnityAsset> filters = null, draws = null;
		for ( int i = Math.Max( first, 0 ); i < first + count && i < preload.Length; i++ )
		{
			var loaded = file.Resolve( ((UnityStruct)preload[i]).AsPointer() );
			int classId = loaded.ClassId;
			if ( classId == ClassId.MeshFilter ) (filters ??= []).Add( loaded );
			if ( classId is ClassId.MeshFilter or ClassId.SkinnedMeshRenderer or ClassId.SpriteRenderer ) (draws ??= []).Add( loaded );
			meshed |= classId is ClassId.MeshFilter or ClassId.SkinnedMeshRenderer;
			mesh |= classId == ClassId.Mesh;
			sprited |= classId == ClassId.SpriteRenderer;
			sprite |= classId is ClassId.Sprite or ClassId.Texture2D;
			particles |= classId == ClassId.ParticleSystem;
		}

		// A mesh or a picture loaded with it can be a particle system's, and what would draw one still have
		// none: one of them has to name its own.
		bool drawn = false;
		for ( int i = 0; ((meshed && mesh) || (sprited && sprite)) && !drawn && i < draws.Count; i++ )
			drawn = draws[i].Read().Pointer( draws[i].ClassId == ClassId.SpriteRenderer ? "m_Sprite" : "m_Mesh" ).PathId != 0 && Shows( draws[i], prefab );

		// One of the meshes Unity builds in isn't among what is loaded: what draws it says so itself.
		for ( int i = 0; !drawn && filters is not null && i < filters.Count; i++ )
			drawn = UnityMesh.BuiltIn( filters[i], filters[i].Read().Pointer( "m_Mesh" ) ) is not null;
		return (drawn, particles);
	}

	// A material by this name is one the game draws nothing with: it is on what is there to be clicked.
	const string Unseen = "Invisible";

	/// <summary>
	/// Whether something that draws is the prefab's own and is seen: what is loaded with a prefab includes
	/// what the prefabs it names draw. It is seen unless it or something it hangs from is shrunk to nothing,
	/// as what the game grows when it is used is, it is switched off, or its only material is one that draws nothing.
	/// </summary>
	static bool Shows( UnityAsset draws, UnityAsset prefab )
	{
		var gameObject = draws.Resolve( draws.Read().Pointer( "m_GameObject" ) );
		if ( !gameObject.IsValid || gameObject.Read() is not { } owner ) return false;
		if ( draws.ClassId != ClassId.MeshFilter && !draws.Read().Bool( "m_Enabled" ) ) return false;
		UnityAsset transform = default;
		foreach ( UnityStruct component in owner.Array( "m_Component" ) )
		{
			var held = gameObject.Resolve( component.Pointer( "component" ) );
			if ( held.ClassId is ClassId.Transform or ClassId.RectTransform ) transform = held;
			if ( held.ClassId != ClassId.MeshRenderer ) continue;
			if ( !held.Read().Bool( "m_Enabled" ) ) return false;
			if ( held.Read().Array( "m_Materials" ) is not { Length: 1 } materials ) continue;
			var material = held.Resolve( ((UnityStruct)materials[0]).AsPointer() );
			if ( material.IsValid && material.Read()?.String( "m_Name" ) == Unseen ) return false;
		}
		for ( int depth = 0; transform.IsValid && depth < 64; depth++ )
		{
			var data = transform.Read();
			var scale = data.Struct( "m_LocalScale" );
			if ( scale.Float( "x" ) == 0 && scale.Float( "y" ) == 0 && scale.Float( "z" ) == 0 ) return false;
			var parent = data.Pointer( "m_Father" );
			if ( parent.IsNull ) return transform.Resolve( data.Pointer( "m_GameObject" ) ).Equals( prefab );
			transform = transform.Resolve( parent );
		}
		return false;
	}

	/// <summary>
	/// Whether an object is laid out on a canvas, as the game's menus and panels are.
	/// </summary>
	static bool IsInterface( UnityAsset gameObject )
	{
		foreach ( UnityStruct component in gameObject.Read().Array( "m_Component" ) )
		{
			if ( gameObject.Resolve( component.Pointer( "component" ) ).ClassId == ClassId.RectTransform ) return true;
		}
		return false;
	}

	static void Register( MountContext context, HashSet<string> registered, string path, UnityAsset asset )
	{
		// A path can list several objects, such as a texture and the sprites cut from it.
		var (type, loader) = asset.ClassId switch
		{
			ClassId.Texture2D => (ResourceType.Texture, (ResourceLoader)new TextureLoader( asset )),
			ClassId.Material => (ResourceType.Material, new MaterialLoader( asset )),
			ClassId.GameObject => (ResourceType.Model, new ModelLoader( asset )),
			ClassId.AudioClip => (ResourceType.Sound, new SoundLoader( asset )),
			_ => (ResourceType.None, null)
		};
		if ( loader is null || !registered.Add( $"{type}:{path}" ) ) return;
		context.Add( type, path, loader );
	}

	protected override void Shutdown()
	{
		lock ( live )
		{
			if ( live.TryGetValue( Ident, out var known ) && known == this ) live.Remove( Ident );
		}
		lock ( textures ) textures.Clear();
		lock ( materials ) materials.Clear();
		lock ( shaderStates ) shaderStates.Clear();
		lock ( spriteMaterials ) spriteMaterials.Clear();
		lock ( changedMaterials ) changedMaterials.Clear();
		lock ( effects ) effects.Clear();
		lock ( sheets ) sheets.Clear();
		lock ( sprites )
		{
			sprites.Clear();
			spritesNamed = null;
		}
		prefabs.Clear();
		content.Clear();
	}

	/// <summary>
	/// Unity is left-handed with Y up, s&amp;box is right-handed with Z up.
	/// </summary>
	internal Vector3 ToEngine( System.Numerics.Vector3 position ) => new Vector3( position.Z, -position.X, position.Y ) * UnitsToInches;

	internal static Vector3 ToEngineDirection( System.Numerics.Vector3 direction ) => new Vector3( direction.Z, -direction.X, direction.Y );

	// Mirroring the axes turns a rotation's axis the other way round.
	internal static Rotation ToEngine( System.Numerics.Quaternion rotation ) => new( -rotation.Z, rotation.X, -rotation.Y, rotation.W );
}
