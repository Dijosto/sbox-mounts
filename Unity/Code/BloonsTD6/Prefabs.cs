using Sandbox;
using Unity.Base;
using Sandbox.Mounting;
using System;

namespace Unity.BloonsTD6;

/// <summary>
/// A prefab the mount makes of one of the game's models, for placing in a scene.
/// </summary>
internal abstract class EntityPrefab( string title, string model ) : ResourceLoader<BloonsTD6Mount>
{
	PrefabFile prefab;

	protected string ModelPath => $"mount://{BloonsTD6Mount.MountIdent}/{model}";

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", ModelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			Build( root, Model.Load( ModelPath ) );
		}
		return prefab = builder.Create();
	}

	protected abstract void Build( GameObject root, Model model );

	/// <summary>
	/// Has the prefab's thumbnail taken looking a given way, for a picture that has only one side to see.
	/// </summary>
	protected static void ViewFrom( GameObject root, Rotation looking )
	{
		var camera = new GameObject( root, true, "Thumbnail" ) { LocalRotation = looking }.AddComponent<ThumbnailCamera>();
		camera.FitToBounds = true;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		base.Shutdown();
	}
}

internal sealed class BloonPrefab( BloonKind kind ) : EntityPrefab( kind.Title, $"{kind.Model}.prefab.vmdl" )
{
	protected override void Build( GameObject root, Model model )
	{
		root.Tags.Add( "npc" );
		// A blimp is given the model of each stage of its damage as it takes it.
		var renderer = UnityMotionPlayer.Draw( new GameObject( root, true, "Model" ), model, kind.Stock.Has( BloonKind.BlimpTag ) );

		// A bloon's picture is as wide as the bloon; a blimp is as wide as its body is across.
		var size = model.Bounds.Size;
		float radius = size.y / 2;
		var collider = root.AddComponent<SphereCollider>();
		collider.Radius = radius;

		// Some the game counts as blimps are drawn flat, as bloons are.
		if ( !kind.Stock.Has( BloonKind.BlimpTag ) || size.x < 1 )
		{
			renderer.GameObject.AddComponent<FaceCamera>();
			ViewFrom( root, Rotation.FromYaw( 180 ) );
		}

		var bloon = root.AddComponent<Bloon>();
		bloon.Kind = kind.Name;
		bloon.Art = renderer;
		bloon.Radius = radius;
		bloon.DisplayName = kind.Title;
		bloon.EyeHeight = 0;
	}
}

internal sealed class MonkeyPrefab( MonkeyKind kind, string model, string flown = null ) : EntityPrefab( kind.Title, model )
{
	// A monkey throws from this far up its height.
	const float ThrowFrom = 0.6f;

	protected override void Build( GameObject root, Model model )
	{
		root.Tags.Add( "npc" );
		var renderer = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		UnityMotionPlayer.Follow( renderer );

		var bounds = model.Bounds;
		var collider = root.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = bounds.Size;
		// A tower is picked up by its body, which the tower itself holds still until then.
		Companion.Fix( root );

		Tower monkey = kind.Hero ? root.AddComponent<Hero>() : root.AddComponent<Monkey>();
		monkey.Kind = kind.Name;
		monkey.Renderer = renderer;
		monkey.DisplayName = kind.Title;
		monkey.EyeHeight = bounds.Mins.z + bounds.Size.z * ThrowFrom;

		// What a tower flies is in the prefab so that its picture shows it. The tower puts its own in the air when it starts.
		if ( flown is null || Model.Load( flown ) is not { IsError: false } aircraft ) return;
		var pictured = new GameObject( root, true, Tower.Pictured ) { LocalPosition = Vector3.Up * (Tower.Flies * BloonsTD6Mount.Scale) };
		var shown = pictured.AddComponent<SkinnedModelRenderer>();
		shown.Model = aircraft;
		shown.UseAnimGraph = false;
		UnityMotionPlayer.Follow( shown );
	}
}

/// <summary>
/// The pieces a track is laid with, and the spawner that sends bloons down it.
/// </summary>
internal sealed class ItemPrefab( ItemPrefab.Item item ) : EntityPrefab( item.Title, item.Model )
{
	internal sealed record Item( string Name, string Title, string Model, Action<GameObject, ModelRenderer> Build );

	// The arrows the game draws along a track, and the beacon that calls down one of its powers.
	const string Arrow = "Assets/TrackArrows/TrackArrow.prefab.vmdl", Beacon = "Assets/Powers/GraphicsPowersPro/Prefabs/SuperMonkeyStormPro/SMSProBeacon.prefab.vmdl";

	// An arrow lies this far off the ground it is put on.
	const float ArrowHeight = 2, ArrowThickness = 4;

	public static readonly Item[] All =
	[
		new( "bloon_start", "Bloon Start", Arrow, ( root, renderer ) => Mark( root, renderer, TrackMarker.Kinds.Start, Color.Green ) ),
		new( "bloon_track_point", "Bloon Track Point", Arrow, ( root, renderer ) => Mark( root, renderer, TrackMarker.Kinds.Point, Color.White ) ),
		new( "bloon_finish", "Bloon Finish", Arrow, ( root, renderer ) => Mark( root, renderer, TrackMarker.Kinds.Finish, Color.Red ) ),
		new( "bloon_spawner", "Bloon Spawner", Beacon, ( root, renderer ) =>
		{
			var bounds = renderer.Model.Bounds;
			var collider = root.AddComponent<BoxCollider>();
			collider.Center = bounds.Center;
			collider.Scale = bounds.Size;
			root.AddComponent<BloonSpawner>();
		} )
	];

	static void Mark( GameObject root, ModelRenderer renderer, TrackMarker.Kinds kind, Color tint )
	{
		// The arrow is a picture drawn pointing up: it is laid on the ground, pointing the way the marker faces.
		renderer.Tint = tint;
		renderer.LocalPosition = Vector3.Up * ArrowHeight;
		renderer.LocalRotation = Rotation.LookAt( Vector3.Up, Vector3.Forward );
		var size = renderer.Model.Bounds.Size;
		var collider = root.AddComponent<BoxCollider>();
		collider.Center = Vector3.Up * ArrowHeight;
		collider.Scale = new Vector3( size.z, size.y, ArrowThickness );
		root.AddComponent<TrackMarker>().Kind = kind;
		ViewFrom( root, Rotation.FromPitch( 90 ) );
	}

	protected override void Build( GameObject root, Model model )
	{
		var renderer = UnityMotionPlayer.Draw( new GameObject( root, true, "Model" ), model );
		item.Build( root, renderer );
	}
}
