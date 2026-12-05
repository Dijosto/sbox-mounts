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
		foreach ( var name in files.FindFile( BundleFolder, "*.bundle" ) )
		{
			var path = $"{BundleFolder}/{name}";
			content.AddBundle( () => files.OpenRead( path ) );
		}

		registered.Clear();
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
					Listed( entry.String( "first" ), asset );
					// Effects and interface prefabs draw no mesh or sprite, so there is no model to make of them.
					if ( asset.ClassId == ClassId.GameObject && (!DrawsSomething( file, preload, listed.Int( "preloadIndex" ), listed.Int( "preloadSize" ) ) || IsInterface( asset )) ) continue;
					Register( context, registered, entry.String( "first" ), asset );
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
	/// Reads a whole file of the game's install, or null if it has none by that path.
	/// </summary>
	private protected byte[] ReadGameFile( string path ) => files.FileExists( path ) ? files.ReadAllBytes( path ).ToArray() : null;

	/// <summary>
	/// Told of each asset the game lists by a path, for a game that keeps data of its own among them.
	/// </summary>
	private protected virtual void Listed( string path, UnityAsset asset ) { }

	/// <summary>
	/// Lists what a game adds to its assets: the things of its own that can be placed in a scene.
	/// </summary>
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
	/// Whether the objects a bundle loads along with an asset include anything a model is built from.
	/// </summary>
	static bool DrawsSomething( UnityFile file, object[] preload, int first, int count )
	{
		for ( int i = Math.Max( first, 0 ); i < first + count && i < preload.Length; i++ )
		{
			if ( file.Resolve( ((UnityStruct)preload[i]).AsPointer() ).ClassId is ClassId.MeshFilter or ClassId.SkinnedMeshRenderer or ClassId.SpriteRenderer ) return true;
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
		lock ( textures ) textures.Clear();
		lock ( materials ) materials.Clear();
		lock ( shaderStates ) shaderStates.Clear();
		lock ( spriteMaterials ) spriteMaterials.Clear();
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
