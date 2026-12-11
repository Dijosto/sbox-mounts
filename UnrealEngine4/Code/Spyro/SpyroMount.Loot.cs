using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Spyro;

public sealed partial class SpyroMount
{
	// The item each kind of thing in the game's inventory is picked up as: EIT_RedGem, a red gem.
	readonly Dictionary<string, string> lootItems = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Lists an item for every blueprint of something to pick up, and notes which kind of the game's inventory each is:
	/// what a chest or an enemy holds is said by kind.
	/// </summary>
	// What a thing that breaks breaks into, by its class: its pieces' models and the effect of its breaking.
	readonly Dictionary<string, (List<string> Pieces, string Effect)> breaks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Sets out the pieces of every chest: the mesh a chest's class names to break apart, a model to each piece.
	/// </summary>
	void AddBreaks( MountContext context, List<string> blueprints )
	{
		foreach ( string blueprint in blueprints.OrderBy( b => b, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !blueprint.Contains( "/TreasureChest/", StringComparison.OrdinalIgnoreCase ) ) continue;
			try
			{
				ClassComponents( blueprint, out var defaults );
				if ( defaults.Object( "VFX_DestructibleMesh" ).Path is not { } broken ) continue;
				var mesh = new UnrealSkeletalMesh( Content.Find( broken ) );
				string whole = Referred( blueprint, "StaticMesh" );
				var pieces = new List<string>();

				// The first piece is the whole of it, unbroken; the rest are what that breaks into.
				var named = mesh.Lods[0].Sections.Where( s => s.BoneMap.Length > 0 && s.Triangles > 0 ).Select( s => mesh.Bones[s.BoneMap[0]].Name ).Distinct().ToList();
				foreach ( string bone in named.Skip( 1 ) )
				{
					string path = $"{ResourcePath( broken )}/{bone.ToLowerInvariant()}.vmdl";
					context.Add( ResourceType.Model, path, new ChunkLoader( broken, bone, whole ) );
					pieces.Add( $"mount://{Ident}/{path}" );
				}
				string effect = null;
				foreach ( var item in mesh.Properties.Array( "FractureEffects" ) )
					if ( item is UnrealProperties fracture && fracture.Object( "ParticleSystem" ).Path is { } burst ) effect = ResourceUri( burst, "prefab" );
				breaks[blueprint[(blueprint.LastIndexOf( '/' ) + 1)..] + "_C"] = (pieces, effect);
			}
			catch ( Exception e )
			{
				Log.Warning( $"{blueprint} pieces: {e.Message}" );
			}
		}
	}

	void AddLoot( MountContext context, List<string> blueprints )
	{
		AddBreaks( context, blueprints );
		foreach ( string blueprint in blueprints.OrderBy( b => b, StringComparer.OrdinalIgnoreCase ) )
		{
			string name = blueprint[(blueprint.LastIndexOf( '/' ) + 1)..];
			if ( !blueprint.Contains( "/Loot/Loot_Spyro", StringComparison.OrdinalIgnoreCase ) || !name.StartsWith( "BP_" ) ) continue;
			UnrealProperties defaults;
			try
			{
				ClassComponents( blueprint, out defaults );
			}
			catch ( Exception )
			{
				continue;
			}
			if ( !defaults.Has( "LootCollectedSFX" ) || !defaults.Has( "InventoryType_Loot" ) ) continue;

			string file = name[3..].ToLowerInvariant();
			string title = Spaced( name[3..].Replace( "S1_", "" ).Replace( "S2_", "" ).Replace( "S3_", "" ) );
			context.Add( ResourceType.PrefabFile, $"entities/items/{file}.prefab", new LootPrefab( blueprint, title ) );
			string item = $"mount://{Ident}/entities/items/{file}.prefab";
			if ( defaults.Get( "InventoryType_Loot" )?.ToString() is { } kind ) lootItems.TryAdd( kind[(kind.LastIndexOf( ':' ) + 1)..], item );

			// An extra life is no kind of its own class's saying: the game knows it by name.
			if ( file == "s1_1-up" ) lootItems["EIT_Life"] = item;
		}
	}

	sealed class LootPrefab( string blueprint, string title ) : ResourceLoader<SpyroMount>
	{
		PrefabFile prefab;

		protected override Task<object> LoadAsync()
		{
			var parts = Host.ClassComponents( blueprint, out var defaults );
			if ( (Host.Referred( blueprint, "StaticMesh" ) ?? Host.LootMesh( parts, defaults )) is not { } mesh ) return Task.FromResult<object>( null );
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
				.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Host.ResourceUri( mesh, "vmdl" ) );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				Host.BuildLoot( new GameObject( true, title ), mesh, parts, defaults, Host.Referred( blueprint, "MaterialInstanceConstant" ), Host.Flare( blueprint ) );
			}
			return Task.FromResult<object>( prefab = builder.Create() );
		}

		protected override void Shutdown() => PrefabBuilder.Destroy( prefab );
	}

	/// <summary>
	/// The mesh a thing to pick up is drawn with: its own, or the one its class keeps for its kind.
	/// </summary>
	string LootMesh( Dictionary<string, (string Class, UnrealProperties Properties)> parts, UnrealProperties defaults )
	{
		foreach ( string name in new[] { "GemMesh", "LootMesh", "Mesh" } )
			if ( parts.TryGetValue( name, out var named ) && named.Properties.Object( "StaticMesh" ).Path is { } path ) return path;
		foreach ( var part in parts )
			if ( part.Value.Class == "StaticMeshComponent" && !part.Key.Contains( "VFX" ) && part.Value.Properties.Object( "StaticMesh" ).Path is { } other ) return other;
		return null;
	}

	/// <summary>
	/// The mesh or material a thing to pick up is given by its class where the class says so only in what it sets
	/// its parts up with: the one its blueprint refers to that is no effect's.
	/// </summary>
	string Referred( string blueprint, string type )
	{
		var package = Content.Package( blueprint );
		for ( int i = 0; i < package.Imports.Length; i++ )
			if ( package.Imports[i].ClassName == type && !package.Imports[i].Name.Contains( "VFX" ) ) return package.ObjectPath( -i - 1 );
		return null;
	}

	/// <summary>
	/// Makes an object a thing to pick up, from its blueprint: its mesh, the region it is taken in, and what
	/// taking it sounds and looks like.
	/// </summary>
	void BuildLoot( GameObject go, string mesh, Dictionary<string, (string Class, UnrealProperties Properties)> parts, UnrealProperties defaults, string material, string flare = null )
	{
		go.NetworkMode = NetworkMode.Object;
		var size = defaults.Vector( "LootScale", new Vector3( 1, 1, 1 ) );
		var body = parts.Values.FirstOrDefault( p => p.Class == "StaticMeshComponent" && p.Properties.Object( "StaticMesh" ).Path == mesh ).Properties ?? new UnrealProperties();
		var visual = new GameObject( go, true, "Mesh" ) { LocalScale = size };
		var renderer = visual.AddComponent<ModelRenderer>();
		renderer.Model = Model.Load( ResourceUri( mesh, "vmdl" ) );
		if ( body.Array( "OverrideMaterials" ).Length > 0 ) Reskin( renderer, body.Array( "OverrideMaterials" ) );
		else if ( material is not null && Material.Load( ResourceUri( material, "vmat" ) ) is { } own ) renderer.MaterialOverride = own;

		PlaceGlint( go, parts, size, flare );

		var region = go.AddComponent<SphereCollider>();
		region.IsTrigger = true;
		region.Radius = 24;
		if ( parts.TryGetValue( "CollectionRegion", out var reach ) )
		{
			// Some are drawn in from across a room, which is no region to walk into.
			region.Radius = MathF.Min( reach.Properties.Float( "SphereRadius", 32 ) * reach.Properties.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) ).z * size.z * Scale, 64 );
			region.Center = ToEngine( reach.Properties.Vector( "RelativeLocation" ) * size );
		}
		var loot = go.AddComponent<Loot>();
		loot.Title = go.Name;
		Looted( loot, defaults );
	}

	/// <summary>The star a gem's class shows it by from far off, where its blueprint names one of its own colour.</summary>
	string Flare( string blueprint )
	{
		var package = Content.Package( blueprint );
		for ( int i = 0; i < package.Imports.Length; i++ )
			if ( package.Imports[i].ClassName == "MaterialInstanceConstant" && package.Imports[i].Name.Contains( "_CF_" ) ) return package.ObjectPath( -i - 1 );
		return null;
	}

	/// <summary>
	/// The star a gem is seen by from across a level: a plane whose near level of detail draws nothing and whose
	/// far ones draw a flare, each larger than the last, turned to the camera by its material.
	/// </summary>
	void PlaceGlint( GameObject go, Dictionary<string, (string Class, UnrealProperties Properties)> parts, Vector3 size, string flare )
	{
		foreach ( var part in parts.Values )
		{
			if ( part.Class != "StaticMeshComponent" || part.Properties.Object( "StaticMesh" ).Path is not { } path || !path.Contains( "Gem_Plane" ) ) continue;
			PlaceGlint( go, path, part.Properties.Array( "OverrideMaterials" ), size.z, flare );
			return;
		}
	}

	void PlaceGlint( GameObject go, string path, object[] overrides, float size, string flare )
	{
		{
			if ( Content.Find( path ) is not { Class: "StaticMesh" } export ) return;
			var plane = new UnrealStaticMesh( export );
			var (distances, sizes) = (new List<float>(), new List<float>());
			string drawn = null;
			for ( int lod = 1; lod < plane.Lods.Length; lod++ )
			{
				if ( plane.ScreenSizes[lod] <= 0 || plane.Lods[lod].Sections.Length == 0 ) continue;
				int slot = plane.Lods[lod].Sections[0].Material;
				drawn ??= flare ?? (slot < overrides.Length && overrides[slot] is UnrealObject { IsNull: false } named ? named.Path : null);
				float width = 0;
				foreach ( var corner in plane.Lods[lod].Positions ) width = MathF.Max( width, MathF.Abs( corner.x ) * 2 );

				// A level of detail begins where the mesh's sphere is so much of the screen's width.
				distances.Add( plane.Radius * size / plane.ScreenSizes[lod] * Scale );
				sizes.Add( width * size * Scale );
			}
			if ( drawn is null || distances.Count == 0 || Content.Find( drawn ) is not { } instance ) return;
			var material = UnrealMaterial.Read( instance, masters );
			if ( !material.Textures.TryGetValue( "Color map", out var picture ) ) return;
			var glint = go.AddComponent<Glint>();
			glint.Distances = distances;
			glint.Sizes = sizes;
			glint.Texture = Texture.Load( ResourceUri( picture, "vtex" ) );
			glint.Tint = material.Vector( "Color Tint", Color.White ).WithAlpha( 1 );
			glint.Spin = material.Scalar( "Spin Speed", 0 );
			glint.Pulse = material.Scalar( "Emissive Pulse Time Mulitplier", 0 );
			glint.Sharpness = material.Scalar( "Emissive Pulse Power", 1 );
			glint.Least = material.Scalar( "Emissive Pulse Low Val", 0 );
			return;
		}
	}

	void Looted( Loot loot, UnrealProperties actor )
	{
		// What plays about it while it lies there: the game starts that itself, from the same place as the rest.
		if ( actor.Object( "LootAmbientVFX" ).Path is { } ambient && Content.Find( ambient ) is { Class: "ParticleSystem" } system )
			BuildParticles( new GameObject( loot.GameObject, true, "Ambient" ), UnrealParticleSystem.Read( system ) );
		loot.Value = actor.Int( "LootValue", 1 );
		loot.Wait = actor.Float( "CollectionDelayTime", 0.3f );
		loot.CollectSound = SoundEventUri( actor.Object( "LootCollectedSFX" ).Path );
		loot.CollectEffect = actor.Object( "LootCollectedVFX" ).Path is { } effect ? ResourceUri( effect, "prefab" ) : null;
	}

	/// <summary>
	/// All an actor is made of, placed under one object standing where the actor's root does: something that
	/// goes all at once when it is taken or broken.
	/// </summary>
	GameObject Whole( GameObject parent, UnrealLevel.Placed root, string name, Func<UnrealLevel.Placed, bool> placing )
	{
		var go = Stand( parent, root );
		go.Name = name;
		go.IsStatic = false;
		go.WorldScale = 1;
		go.NetworkMode = NetworkMode.Object;
		foreach ( var part in root.Level.Siblings( root ) )
			if ( placing( part ) ) PlaceComponent( go, part );
		foreach ( var child in go.Children ) child.IsStatic = false;
		return go;
	}

	/// <summary>
	/// A gem, or whatever else is to be picked up: gone when a player has walked into it.
	/// </summary>
	bool PlaceLoot( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Owner is not { } actor || !actor.Has( "LootCollectedSFX" ) || !actor.Has( "InventoryType_Loot" ) ) return false;
		if ( actor.Object( "RootComponent" ).Name != placed.Name ) return true;

		// The region it is taken in is its own to make.
		float reach = 0;
		var middle = Vector3.Zero;
		UnrealLevel.Placed taken = null, star = null;
		var go = Whole( parent, placed, Spaced( (placed.OwnerClass ?? "Loot").Replace( "BP_", "" ).Replace( "S1_", "" ).Replace( "S2_", "" ).Replace( "S3_", "" ).Replace( "_C", "" ) ), part =>
		{
			// The plane of a gem's far-off star is the star's to draw.
			if ( part.Class == "StaticMeshComponent" && part.Properties.Object( "StaticMesh" ).Path is { } plane && plane.Contains( "Gem_Plane" ) )
			{
				star ??= part;
				return false;
			}
			if ( part.Class != "SphereComponent" ) return true;
			if ( part.Name == "CollectionRegion" ) taken = part;
			return false;
		} );
		if ( taken is not null )
		{
			reach = taken.Properties.Float( "SphereRadius", 32 ) * MathF.Abs( taken.Scale.z ) * Scale;
			middle = go.WorldTransform.PointToLocal( ToEngine( taken.Position ) );
		}

		if ( star is not null ) PlaceGlint( go, star.Properties.Object( "StaticMesh" ).Path, star.Properties.Array( "OverrideMaterials" ), MathF.Abs( star.Scale.z ), null );

		// It is walked through, not into.
		foreach ( var solid in go.GetComponentsInChildren<Collider>().ToList() ) solid.Destroy();
		var region = go.AddComponent<SphereCollider>();
		region.IsTrigger = true;
		region.Radius = reach > 0 ? reach : 24;
		region.Center = middle;
		Looted( go.AddComponent<Loot>(), actor );
		return true;
	}

	/// <summary>
	/// What an actor gives up when it is broken or beaten, as the items those are picked up as: its place in the
	/// game's saves lists them by kind.
	/// </summary>
	List<string> Holds( UnrealLevel.Placed placed )
	{
		var held = new List<string>();

		// A level is numbered for the game of the three it is from (/LS203_IdolSprings), and what is held is listed
		// for each of them: only its own game's is given up.
		string level = placed.Export.Package.Name;
		int game = level.Length > 4 && level.StartsWith( "/LS" ) && char.IsDigit( level[3] ) ? level[3] - '0' : 1;
		var save = placed.Level.Siblings( placed ).Find( s => s.Class == "PhasmidObjectSaveComponent" );
		foreach ( var entry in save?.Properties.Struct( "objectSaveData" )?.Array( "saveDataList" ) ?? [] )
		{
			if ( entry is not UnrealProperties item || item.Struct( "itemData" )?.Get( "itemType" )?.ToString() is not { } kind ) continue;
			kind = kind[(kind.LastIndexOf( ':' ) + 1)..];
			int of = kind.StartsWith( "EIT_S2" ) ? 2 : kind.StartsWith( "EIT_S3" ) ? 3 : 1;
			if ( of != 1 && of != game ) continue;
			if ( of == 1 && game != 1 && lootItems.ContainsKey( kind.Replace( "EIT_", $"EIT_S{game}" ) ) && Listed( save, $"EIT_S{game}" ) ) continue;
			if ( lootItems.TryGetValue( kind, out var prefab ) ) held.Add( prefab );
		}
		return held;
	}

	static bool Listed( UnrealLevel.Placed save, string prefix )
	{
		foreach ( var entry in save.Properties.Struct( "objectSaveData" )?.Array( "saveDataList" ) ?? [] )
			if ( entry is UnrealProperties item && item.Struct( "itemData" )?.Get( "itemType" )?.ToString() is { } kind && kind.Contains( prefix ) ) return true;
		return false;
	}

	/// <summary>
	/// A treasure chest: it breaks when it is hit, and what it held springs out.
	/// </summary>
	bool PlaceChest( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Owner is not { } actor || !actor.Has( "BreakSound" ) || !actor.Has( "TreasureChest_Scale" ) ) return false;
		if ( actor.Object( "RootComponent" ).Name != placed.Name ) return true;

		var go = Whole( parent, placed, Spaced( (placed.OwnerClass ?? "Chest").Replace( "BP_", "" ).Replace( "_C", "" ) ), part => part.Class != "SphereComponent" );
		var chest = go.AddComponent<Breakable>();
		chest.BreakSound = SoundEventUri( actor.Object( "BreakSound" ).Path );
		chest.Holds = Holds( placed );
		if ( placed.OwnerClass is { } type && breaks.TryGetValue( type, out var broken ) ) (chest.Pieces, chest.BreakEffect) = (broken.Pieces, broken.Effect);
		chest.Breaks = new[] { "breakOnCharge?", "breakOnFlame?", "breakOnHeadbash?", "breakOnSuperCharge?", "breakOnSuperFlame?" }.Any( way => actor.Bool( way ) );
		return true;
	}
}
