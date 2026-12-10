using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

/// <summary>
/// A game built with Unreal Engine 4, mounted from the paks it ships.
/// </summary>
public abstract partial class UnrealGameMount : BaseGameMount
{
	BaseFileSystem files;
	internal UnrealContent Content { get; private set; }

	/// <summary>
	/// The project's folder in the game's install directory: the one holding Content/Paks.
	/// </summary>
	protected abstract string ProjectName { get; }

	/// <summary>
	/// How many inches one of Unreal's centimetres covers.
	/// </summary>
	protected internal virtual float Scale => 1f / 2.54f;

	/// <summary>
	/// The largest side a texture is loaded at. Larger ones start from a smaller mip.
	/// </summary>
	protected virtual int MaxTextureSize => 2048;

	protected override void Initialize( InitializeContext context )
	{
		if ( context.IsAppInstalled( SteamAppId.Value ) ) files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = files is not null;
	}

	protected override Task Mount( MountContext context )
	{
		Content = new UnrealContent();
		lock ( mounted ) mounted[Ident] = this;
		var worlds = new List<string>();
		var systems = new List<string>();
		var blueprints = new List<string>();
		var audio = new List<(string Name, string Path)>();
		string folder = $"{ProjectName}/Content/Paks";
		foreach ( var name in files.FindFile( folder, "*.pak" ) )
		{
			string path = $"{folder}/{name}";
			Content.Add( new PakFile( () => files.OpenRead( path ) ) );
		}

		foreach ( var asset in AssetRegistry.Read( Content.ReadFile( $"{ProjectName}/AssetRegistry.bin" ) ) )
		{
			// Only a package's main asset is listed: the objects inside it load with it.
			if ( !asset.Package.EndsWith( $"/{asset.Name}", StringComparison.OrdinalIgnoreCase ) ) continue;
			string path = asset.Package.TrimStart( '/' );
			string source = $"{asset.Package}.{asset.Name}";
			switch ( asset.Class )
			{
				case "World":
					worlds.Add( asset.Package );
					break;
				case "AnimSequence":
					if ( ReferencePath( asset.Tags.GetValueOrDefault( "Skeleton" ) ) is { } skeleton )
					{
						if ( !animations.TryGetValue( skeleton, out var made ) ) animations[skeleton] = made = [];
						made.Add( source );
					}
					break;
				case "StaticMesh":
					context.Add( ResourceType.Model, path, new StaticMeshLoader( source ) );
					break;
				case "SkeletalMesh":
					context.Add( ResourceType.Model, path, new SkeletalMeshLoader( source ) );
					break;
				case "AkAudioEvent":
					audio.Add( (asset.Name, path) );
					break;
				case "Blueprint":
					blueprints.Add( asset.Package );
					break;
				case "ParticleSystem":
					systems.Add( source );
					break;
				case "Texture2D":
					context.Add( ResourceType.Texture, path, new TextureLoader( source ) );
					break;
				case "Material":
				case "MaterialInstanceConstant":
					context.Add( ResourceType.Material, path, new MaterialLoader( source ) );
					break;
			}
		}

		AddParticles( context, systems );
		AddSounds( context, audio );
		AddGame( context, blueprints );

		// A world streamed in by another is a part of that one's level, not a level to visit.
		var parts = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var world in worlds )
		{
			if ( Content.Package( world ) is not { } package ) continue;
			foreach ( var export in package.Exports )
			{
				// A world holds the materials made for single meshes placed in it.
				if ( package.ClassName( export ) is "MaterialInstanceDynamic" or "MaterialInstanceConstant" )
				{
					string made = new UnrealExport( package, export ).Path;
					context.Add( ResourceType.Material, ResourcePath( made ), new MaterialLoader( made ) );
					continue;
				}

				// And the meshes its components bend along curves, each bent its own way.
				if ( package.ClassName( export ) == "SplineMeshComponent" )
				{
					string bent = new UnrealExport( package, export ).Path;
					context.Add( ResourceType.Model, $"{ResourcePath( bent )}.vmdl", new SplineMeshLoader( bent ) );
					continue;
				}
				if ( package.ClassName( export )?.StartsWith( "LevelStreaming" ) != true ) continue;
				var streaming = new UnrealExport( package, export ).Properties();
				if ( (streaming.String( "WorldAsset" ) ?? streaming.Object( "WorldAsset" ).Path) is { } streamed ) parts.Add( streamed.Split( '.' )[0] );
			}
		}
		foreach ( var world in worlds )
			context.Add( ResourceType.Scene, world.TrimStart( '/' ), new LevelScene( world ) { Flags = parts.Contains( world ) ? ResourceFlags.DeveloperOnly : default } );
		Levels = worlds;

		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		lock ( textures ) textures.Clear();
		lock ( materials ) materials.Clear();
		animations.Clear();
		lock ( masters ) masters.Clear();
		banks = null;
		soundEvents.Clear();
		Content = null;
	}

	/// <summary>
	/// A position in Unreal's space, in the engine's: centimetres become inches, and Y is mirrored
	/// because Unreal's space is left-handed.
	/// </summary>
	/// <summary>
	/// Every world the game has: the levels whole, and the parts they are streamed in as.
	/// </summary>
	internal IReadOnlyList<string> Levels { get; private set; } = [];

	internal Vector3 ToEngine( Vector3 position ) => new Vector3( position.x, -position.y, position.z ) * Scale;

	internal static Vector3 ToEngineDirection( Vector3 direction ) => new( direction.x, -direction.y, direction.z );

	/// <summary>
	/// Where the mount lists an object: its package's name without the leading slash. An object inside
	/// another, such as a material made for one mesh placed in a level, is listed under its package by its own path.
	/// </summary>
	internal static string ResourcePath( string objectPath )
	{
		int dot = objectPath.IndexOf( '.' );
		string package = (dot < 0 ? objectPath : objectPath[..dot]).TrimStart( '/' );
		int inner = objectPath.IndexOf( ':' );
		if ( inner < 0 ) return package;
		string within = objectPath[(inner + 1)..];
		if ( within.StartsWith( "PersistentLevel." ) ) within = within["PersistentLevel.".Length..];
		return $"{package}/{within.Replace( '.', '/' )}";
	}
}
