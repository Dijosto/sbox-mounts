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
		switch ( placed.Class )
		{
			case "StaticMeshComponent":
				PlaceMesh( parent, placed );
				break;
			case "PointLightComponent":
				{
					var light = Stand( parent, placed ).AddComponent<PointLight>();
					light.LightColor = LightColor( placed.Properties );
					light.Radius = placed.Properties.Float( "AttenuationRadius", 1000 ) * Scale;
					light.Shadows = placed.Properties.Bool( "CastShadows", true ) && placed.Properties.Bool( "CastDynamicShadows", true );
					break;
				}
			case "SpotLightComponent":
				{
					var light = Stand( parent, placed ).AddComponent<SpotLight>();
					light.LightColor = LightColor( placed.Properties );
					light.Radius = placed.Properties.Float( "AttenuationRadius", 1000 ) * Scale;
					light.ConeOuter = placed.Properties.Float( "OuterConeAngle", 44 );
					light.ConeInner = placed.Properties.Float( "InnerConeAngle", 0 );
					light.Shadows = placed.Properties.Bool( "CastShadows", true ) && placed.Properties.Bool( "CastDynamicShadows", true );
					break;
				}
			case "DirectionalLightComponent":
				{
					var light = Stand( parent, placed ).AddComponent<DirectionalLight>();
					light.LightColor = LightColor( placed.Properties );
					light.Shadows = placed.Properties.Bool( "CastShadows", true );
					break;
				}
		}
	}

	/// <summary>
	/// A light's colour at its brightness.
	/// </summary>
	static Color LightColor( UnrealProperties light )
	{
		var color = light.Get( "LightColor", new Color32( 255, 255, 255, 255 ) ).ToColor();
		return color * light.Float( "Intensity", MathF.PI );
	}

	/// <summary>
	/// An object standing where a component stands.
	/// </summary>
	GameObject Stand( GameObject parent, UnrealLevel.Placed placed )
	{
		var rotation = placed.Rotation;
		return new GameObject( true, placed.Name )
		{
			Parent = parent,
			IsStatic = true,
			WorldTransform = new Transform( ToEngine( placed.Position ), ToEngine( new Vector4( rotation.X, rotation.Y, rotation.Z, rotation.W ) ), placed.Scale )
		};
	}

	void PlaceMesh( GameObject parent, UnrealLevel.Placed placed )
	{
		string mesh = placed.Properties.Object( "StaticMesh" ).Path;
		if ( mesh is null ) return;
		var model = Model.Load( ResourceUri( mesh, "vmdl" ) );
		if ( model is null || model.IsError ) return;

		var obj = Stand( parent, placed );
		var renderer = obj.AddComponent<ModelRenderer>();
		renderer.Model = model;
		var overrides = placed.Properties.Array( "OverrideMaterials" );
		for ( int i = 0; i < overrides.Length; i++ )
		{
			// Loaded by its place in the mount: a scene keeps its materials by their paths.
			if ( overrides[i] is not UnrealObject { IsNull: false } material || Content.Find( material.Path ) is null ) continue;
			if ( Material.Load( ResourceUri( material.Path, "vmat" ) ) is { } replacement ) renderer.Materials.SetOverride( i, replacement );
		}
		if ( !placed.Properties.Bool( "CastShadow", true ) ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		// A component collides as its mesh was set up to unless it says otherwise.
		var body = placed.Properties.Struct( "BodyInstance" );
		bool solid = body?.String( "CollisionProfileName" ) != "NoCollision" && body?.String( "CollisionEnabled" )?.EndsWith( "NoCollision" ) != true;
		if ( solid && model.Physics is { Parts.Count: > 0 } )
		{
			var collider = obj.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
	}
}
