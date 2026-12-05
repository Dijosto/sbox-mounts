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

		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in content.Files )
		{
			foreach ( var info in file.Data.Objects )
			{
				if ( info.ClassId != ClassId.AssetBundle ) continue;
				foreach ( UnityStruct entry in file.Data.Read( info ).Array( "m_Container" ) )
					Register( context, registered, entry.String( "first" ), file.Resolve( entry.Struct( "second" ).Pointer( "asset" ) ) );
			}
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	static void Register( MountContext context, HashSet<string> registered, string path, UnityAsset asset )
	{
		// A path can list several objects, such as a texture and the sprites cut from it.
		var (type, loader) = asset.ClassId switch
		{
			ClassId.Texture2D => (ResourceType.Texture, (ResourceLoader)new TextureLoader( asset )),
			ClassId.Material => (ResourceType.Material, new MaterialLoader( asset )),
			ClassId.GameObject => (ResourceType.Model, new ModelLoader( asset )),
			_ => (ResourceType.None, null)
		};
		if ( loader is null || !registered.Add( $"{type}:{path}" ) ) return;
		context.Add( type, path, loader );
	}

	protected override void Shutdown()
	{
		lock ( textures ) textures.Clear();
		lock ( materials ) materials.Clear();
		lock ( shaderNames ) shaderNames.Clear();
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
