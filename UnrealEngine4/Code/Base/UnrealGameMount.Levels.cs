using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	/// <summary>
	/// The mount's path of an object, with the extension its kind of resource has.
	/// </summary>
	internal string ResourceUri( string objectPath, string extension ) => $"mount://{Ident}/{ResourcePath( objectPath )}.{extension}";

	/// <summary>
	/// A world, with every world it streams in beside itself: an Unreal level is split over several,
	/// one for its geometry, one for its lighting, and so on.
	/// </summary>
	sealed class LevelScene( string world ) : SceneLoader<UnrealGameMount>
	{
		protected override void BuildScene()
		{
			var root = new GameObject( true, System.IO.Path.GetFileName( world ) ) { IsStatic = true };
			Add( world, root, new HashSet<string>( StringComparer.OrdinalIgnoreCase ) );
			Host.PlaceSkyReflection( root );
			root.AddComponent<Reflections>();
			Host.FinishLevel( root );
		}

		void Add( string path, GameObject root, HashSet<string> seen )
		{
			if ( !seen.Add( path ) || Host.Content.Package( path ) is not { } package ) return;
			var level = new UnrealLevel( package );
			var part = new GameObject( true, System.IO.Path.GetFileName( path ) ) { Parent = root, IsStatic = true };
			foreach ( var placed in level.Components )
			{
				try
				{
					Host.Place( part, placed );
				}
				catch ( Exception e )
				{
					Log.Warning( $"{path} {placed.Name}: {e.Message}" );
				}
			}
			foreach ( var sub in level.SubLevels ) Add( sub, root, seen );
		}
	}

	/// <summary>
	/// Puts one of a world's components in the scene, if it is of a kind the mount shows.
	/// </summary>
	void Place( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( PlaceActor( parent, placed ) ) return;
		PlaceComponent( parent, placed );
	}

	/// <summary>
	/// Places one component by what kind of thing it is, whatever its actor is.
	/// </summary>
	internal void PlaceComponent( GameObject parent, UnrealLevel.Placed placed )
	{
		// What the game leaves undrawn is still there to stand on: a level's collision is often a mesh of its own.
		if ( placed.Hidden )
		{
			if ( placed.Class == "StaticMeshComponent" ) PlaceMesh( parent, placed, false );
			return;
		}

		if ( placed.Instances is { } copies )
		{
			foreach ( var (position, rotation, scale) in copies ) PlaceMesh( parent, placed with { Position = position, Rotation = rotation, Scale = scale } );
			return;
		}

		switch ( placed.Class )
		{
			case "CapsuleComponent" when placed.OwnerClass == "PlayerStart":
				PlaceSpawn( parent, placed );
				break;
			case "StaticMeshComponent":
				PlaceMesh( parent, placed );
				break;
			case "ParticleSystemComponent":
				// One left switched off waits on something in the game to start it.
				if ( placed.Properties.Bool( "bAutoActivate", true ) && Content.Find( placed.Properties.Object( "Template" ).Path ?? "" ) is { Class: "ParticleSystem" } system )
					BuildParticles( Stand( parent, placed ), UnrealParticleSystem.Read( system ) );
				break;
			case "AkComponent" or "TfbAkComponent":
				PlaceSound( parent, placed );
				break;
			case "SkyLightComponent":
				PlaceSkyLight( parent, placed );
				break;
			case "BrushComponent" when placed.OwnerClass == "BlockingVolume":
				PlaceBlocker( parent, placed );
				break;
			case "SplineMeshComponent":
				PlaceSplineMesh( parent, placed );
				break;
			case "DecalComponent":
				PlaceDecal( parent, placed );
				break;
			case "ExponentialHeightFogComponent":
				PlaceFog( parent, placed );
				break;
			case "SphereReflectionCaptureComponent" or "BoxReflectionCaptureComponent":
				PlaceReflection( parent, placed );
				break;
			case "SkeletalMeshComponent":
				PlaceSkeletalMesh( parent, placed );
				break;
			case "PointLightComponent":
				{
					var light = Stand( parent, placed ).AddComponent<PointLight>();
					light.LightColor = LocalLightColor( placed.Properties );
					light.Radius = placed.Properties.Float( "AttenuationRadius", 1000 ) * Scale;
					light.Attenuation = 1;
					light.Shadows = placed.Properties.Bool( "CastShadows", true ) && placed.Properties.Bool( "CastDynamicShadows", true );
					break;
				}
			case "SpotLightComponent":
				{
					var light = Stand( parent, placed ).AddComponent<SpotLight>();
					light.LightColor = LocalLightColor( placed.Properties );
					light.Radius = placed.Properties.Float( "AttenuationRadius", 1000 ) * Scale;
					light.Attenuation = 1;
					light.ConeOuter = placed.Properties.Float( "OuterConeAngle", 44 );
					light.ConeInner = placed.Properties.Float( "InnerConeAngle", 0 );
					light.Shadows = placed.Properties.Bool( "CastShadows", true ) && placed.Properties.Bool( "CastDynamicShadows", true );
					break;
				}
			case "DirectionalLightComponent":
				{
					// The level's shadows were baked: its sun casts them here whether or not it did while the game ran.
					var light = Stand( parent, placed ).AddComponent<DirectionalLight>();
					light.LightColor = LightColor( placed.Properties ) * (placed.Properties.Float( "Intensity", MathF.PI ) / MathF.PI);
					light.Shadows = placed.Properties.Bool( "CastShadows", true );
					break;
				}
		}
	}

	/// <summary>
	/// Lets a game put what its own kinds of actor are in a world: returns whether it took the component,
	/// which is then placed no other way.
	/// </summary>
	internal virtual bool PlaceActor( GameObject parent, UnrealLevel.Placed placed ) => false;

	/// <summary>
	/// Lets a game look over a world once every part of it is placed.
	/// </summary>
	internal virtual void FinishLevel( GameObject root ) { }

	/// <summary>
	/// Lets a game list what is its own: the things its blueprints make.
	/// </summary>
	internal virtual void AddGame( MountContext context, List<string> blueprints ) { }

	/// <summary>
	/// The socket each component of a blueprint is hung from, for those its construction hangs from one.
	/// </summary>
	internal Dictionary<string, string> ClassSockets( string blueprint )
	{
		var hung = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		string name = blueprint;
		for ( int depth = 0; depth < 8 && name is not null && Content.Package( name ) is { } package; depth++ )
		{
			name = null;
			foreach ( var export in package.Exports )
			{
				if ( export.Name.StartsWith( "Default__" ) && export.Outer == 0 )
				{
					if ( export.Template < 0 && package.ObjectPath( export.Template ) is { } parent && parent.Contains( '.' ) ) name = parent[..parent.IndexOf( '.' )];
					continue;
				}
				if ( package.ClassName( export ) != "SCS_Node" ) continue;
				var node = new UnrealExport( package, export ).Properties();
				if ( node.String( "AttachToName" ) is not { } socket || socket == "None" || node.Object( "ComponentTemplate" ).Name is not { } key ) continue;
				if ( key.EndsWith( "_GEN_VARIABLE" ) ) key = key[..^"_GEN_VARIABLE".Length];
				hung.TryAdd( key, socket );
			}
		}
		return hung;
	}

	/// <summary>
	/// The components a blueprint's class gives its actors, by the names it knows them by, each as the class
	/// leaves it: its own, those of the classes it is made from, and what it changes of theirs.
	/// </summary>
	internal Dictionary<string, (string Class, UnrealProperties Properties)> ClassComponents( string blueprint, out UnrealProperties defaults )
	{
		var parts = new Dictionary<string, (string, UnrealProperties)>( StringComparer.OrdinalIgnoreCase );
		defaults = new UnrealProperties();
		string name = blueprint;
		for ( int depth = 0; depth < 8 && name is not null && Content.Package( name ) is { } package; depth++ )
		{
			name = null;
			foreach ( var export in package.Exports )
			{
				string type = package.ClassName( export ) ?? "";
				if ( export.Name.StartsWith( "Default__" ) && export.Outer == 0 )
				{
					if ( depth == 0 ) defaults = Content.Inherited( new UnrealExport( package, export ) );
					if ( export.Template < 0 && package.ObjectPath( export.Template ) is { } parent && parent.Contains( '.' ) ) name = parent[..parent.IndexOf( '.' )];
					continue;
				}
				if ( export.Outer <= 0 || (!type.EndsWith( "Component" ) && !type.EndsWith( "Component_C" )) ) continue;
				string key = export.Name.EndsWith( "_GEN_VARIABLE" ) ? export.Name[..^"_GEN_VARIABLE".Length] : export.Name;
				if ( parts.ContainsKey( key ) ) continue;
				try
				{
					parts[key] = (type, Content.Inherited( new UnrealExport( package, export ) ));
				}
				catch ( Exception )
				{
					// One that cannot be read is left to the class above.
				}
			}
		}
		return parts;
	}

	/// <summary>
	/// A place players start at, where a capsule the size of one stands: on its feet, facing as it faces.
	/// </summary>
	internal void PlaceSpawn( GameObject parent, UnrealLevel.Placed capsule, bool standing = true )
	{
		var stand = Stand( parent, capsule );
		stand.Name = capsule.OwnerName ?? stand.Name;
		if ( standing ) stand.WorldPosition -= Vector3.Up * capsule.Properties.Float( "CapsuleHalfHeight", 88 ) * capsule.Scale.z * Scale;
		stand.WorldRotation = Rotation.FromYaw( stand.WorldRotation.Yaw() );
		stand.WorldScale = 1;
		stand.AddComponent<SpawnPoint>();
	}

	static Color LightColor( UnrealProperties light ) => light.Get( "LightColor", new Color32( 255, 255, 255, 255 ) ).ToColor();

	/// <summary>
	/// The colour of a point or spot light. Unreal's surfaces take a light of brightness pi as full white, and a
	/// candela lights that much at a metre, falling off with the square of the distance; the engine's
	/// lights of attenuation one are their colour at a hundred inches, falling off the same way.
	/// </summary>
	Color LocalLightColor( UnrealProperties light )
	{
		float candelas = light.Float( "Intensity", 5000 );
		switch ( light.String( "IntensityUnits", "ELightUnits::Unitless" ) )
		{
			case "ELightUnits::Unitless": candelas /= 625; break; // sixteen to the candela, over a hundred squared
			case "ELightUnits::Lumens": candelas /= 4 * MathF.PI; break;
		}
		float metre = 100 * Scale;
		return LightColor( light ) * (candelas * metre * metre / 10000 / MathF.PI);
	}

	/// <summary>
	/// An object standing where a component stands.
	/// </summary>
	internal GameObject Stand( GameObject parent, UnrealLevel.Placed placed )
	{
		var rotation = placed.Rotation;
		return new GameObject( true, placed.Name )
		{
			Parent = parent,
			IsStatic = true,
			WorldTransform = new Transform( ToEngine( placed.Position ), ToEngine( new Vector4( rotation.X, rotation.Y, rotation.Z, rotation.W ) ), placed.Scale )
		};
	}

	/// <summary>
	/// A rigged mesh, playing the animation it was placed with. One driven by an animation blueprint
	/// stands in its idle, which is where the blueprint would start it.
	/// </summary>
	void PlaceSkeletalMesh( GameObject parent, UnrealLevel.Placed placed )
	{
		string mesh = placed.Properties.Object( "SkeletalMesh" ).Path;
		if ( mesh is null ) return;
		var model = Model.Load( ResourceUri( mesh, "vmdl" ) );
		if ( model is null || model.IsError ) return;

		var renderer = Stand( parent, placed ).AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		Reskin( renderer, placed.Properties.Array( "OverrideMaterials" ), true );
		if ( !placed.Properties.Bool( "CastShadow", true ) || !placed.Properties.Bool( "bCastDynamicShadow", true ) ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		string wanted = placed.Properties.String( "AnimationMode" ) == "EAnimationMode::AnimationSingleNode" ? placed.Properties.Struct( "AnimationData" )?.Object( "AnimToPlay" ).Name : null;
		string animation = null, idle = null;
		for ( int i = 0; i < model.AnimationCount; i++ )
		{
			string name = model.GetAnimationName( i );
			if ( wanted is not null && string.Equals( name, wanted, StringComparison.OrdinalIgnoreCase ) ) animation = name;
			if ( !name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) ) continue;

			// The plainest idle: the shortest name, and the first of those.
			if ( idle is null || name.Length < idle.Length || (name.Length == idle.Length && string.CompareOrdinal( name, idle ) < 0) ) idle = name;
		}
		animation ??= idle;
		if ( animation is null ) return;
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = animation;
	}

	/// <summary>
	/// Dresses a placed mesh in the materials its component gives in place of the mesh's own.
	/// </summary>
	internal void Reskin( ModelRenderer renderer, object[] overrides, bool rigged = false )
	{
		for ( int i = 0; i < overrides.Length; i++ )
		{
			// Loaded by its place in the mount: a scene keeps its materials by their paths.
			if ( overrides[i] is not UnrealObject { IsNull: false } material || Content.Find( material.Path ) is not { } found ) continue;

			// A second layer over a rigged mesh is a state its actor blends in as it plays, a flower's scorching for one: it starts as the mesh's own.
			if ( rigged && UnrealMaterial.Read( found, masters ).Textures.ContainsKey( "Diffuse Map L2" ) ) continue;
			if ( Material.Load( ResourceUri( material.Path, "vmat" ) ) is { } replacement ) renderer.Materials.SetOverride( i, replacement );
		}
	}

	/// <summary>
	/// A wall nobody sees: a volume set down to keep the player out, solid in the shapes its brush was cut to.
	/// </summary>
	void PlaceBlocker( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( Content.Find( placed.Properties.Object( "BrushBodySetup" ).Path ?? "" )?.Properties().Struct( "AggGeom" ) is not { } shapes ) return;
		string profile = placed.Properties.Struct( "BodyInstance" )?.String( "CollisionProfileName" ) ?? "";
		if ( profile == "NoCollision" || profile.StartsWith( "Overlap" ) ) return;

		// The shapes are sized here and the object left unsized: a hull keeps its own measure.
		var obj = Stand( parent, placed );
		obj.WorldScale = Vector3.One;
		foreach ( var item in shapes.Array( "ConvexElems" ) )
		{
			if ( item is not UnrealProperties shape ) continue;
			var points = new List<Vector3>();
			foreach ( var corner in shape.Array( "VertexData" ) )
				if ( corner is Vector3 point ) points.Add( ToEngine( point * placed.Scale ) );
			if ( points.Count < 4 ) continue;
			var hull = obj.AddComponent<HullCollider>();
			hull.Type = HullCollider.PrimitiveType.Points;
			hull.Points = points;
			hull.Static = true;
		}
	}

	/// <summary>
	/// A mesh bent along a curve: the model made of this one component's bending of it.
	/// </summary>
	void PlaceSplineMesh( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Properties.Object( "StaticMesh" ).Path is null || !placed.Properties.Bool( "bVisible", true ) ) return;
		var model = Model.Load( ResourceUri( placed.Export.Path, "vmdl" ) );
		if ( model is null || model.IsError ) return;
		var obj = Stand( parent, placed );
		var renderer = obj.AddComponent<ModelRenderer>();
		renderer.Model = model;
		Reskin( renderer, placed.Properties.Array( "OverrideMaterials" ) );

		string profile = placed.Properties.Struct( "BodyInstance" )?.String( "CollisionProfileName" ) ?? "";
		if ( profile == "NoCollision" || profile.StartsWith( "Overlap" ) || model.Physics is not { Parts.Count: > 0 } ) return;
		var collider = obj.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	void PlaceMesh( GameObject parent, UnrealLevel.Placed placed, bool drawn = true )
	{
		string mesh = placed.Properties.Object( "StaticMesh" ).Path;
		if ( mesh is null ) return;
		var model = Model.Load( ResourceUri( mesh, "vmdl" ) );
		if ( model is null || model.IsError ) return;

		// A component collides as its mesh was set up to unless it says otherwise; one that only overlaps is a trigger, and no ground.
		var body = placed.Properties.Struct( "BodyInstance" );
		string profile = body?.String( "CollisionProfileName" ) ?? "";
		bool solid = profile != "NoCollision" && !profile.StartsWith( "Overlap" ) && !profile.Contains( "Trigger" ) && body?.String( "CollisionEnabled" )?.EndsWith( "NoCollision" ) != true && body?.String( "CollisionEnabled" )?.EndsWith( "QueryOnly" ) != true;
		solid = solid && model.Physics is { Parts.Count: > 0 };

		// Left undrawn but set to cast its shadow all the same: a shape put there to shade what lies under it.
		bool shades = !drawn && placed.Properties.Bool( "bCastHiddenShadow" ) && placed.Properties.Bool( "CastShadow", true );
		if ( !drawn && !solid && !shades ) return;

		var overrides = placed.Properties.Array( "OverrideMaterials" );
		if ( drawn && overrides.Length > 0 && overrides[0] is UnrealObject { IsNull: false } first && Content.Find( first.Path ) is { } skin )
		{
			var dome = UnrealMaterial.Read( skin, masters );
			if ( dome.Master == SkyDomeMaster )
			{
				PlaceSky( parent, placed, dome, ResourceUri( first.Path, "sky" ) );
				return;
			}
		}

		var obj = Stand( parent, placed );
		if ( drawn )
		{
			var renderer = obj.AddComponent<ModelRenderer>();
			renderer.Model = model;
			Reskin( renderer, overrides );
			if ( !placed.Properties.Bool( "CastShadow", true ) || !placed.Properties.Bool( "bCastDynamicShadow", true ) ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

			// A copy its level's artist painted is drawn with that paint: where its moss lies, or its sand.
			if ( placed.Class == "StaticMeshComponent" && UnrealLevel.ReadPaint( placed.Export ) is { } paint && paint[0] is { } coat && Array.Exists( coat, c => c.r != 255 || c.g != 255 || c.b != 255 || c.a != 255 ) )
			{
				var painted = obj.AddComponent<Painted>();
				painted.Mount = Ident;
				painted.Mesh = mesh;
				painted.Source = placed.Export.Path;
			}
		}

		if ( shades )
		{
			var shade = obj.AddComponent<ModelRenderer>();
			shade.Model = model;
			shade.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
		}

		if ( solid )
		{
			var collider = obj.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
	}
}
