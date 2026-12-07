using Sandbox;
using Unity.Base;
using System;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// Something a tower makes that lies where it lands until a player comes near enough to pick it up, or its
/// time runs out: a banana from a farm. It is worth what the game says it is.
/// </summary>
[Title( "Collectable" ), Category( "Bloons TD 6" ), Icon( "paid" )]
public sealed class Collectable : Component, Component.ITriggerListener
{
	// How long it takes to land where it is thrown, in seconds, and how high it goes on the way, in the game's units.
	const float Lands = 0.6f, Hops = 12;

	// How long it lies when the game doesn't say, in seconds.
	const float Lies = 15;

	/// <summary>
	/// The model it is drawn as, by the name the game's model gives it.
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )] public string Art { get; set; }

	/// <summary>
	/// What the game says it is worth.
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )] public float Worth { get; set; }

	[Sync( SyncFlags.FromHost )] Vector3 From { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 To { get; set; }

	string[] sounds = [];
	float lasts;
	TimeSince made;
	GameObject picture;
	string dressed;

	/// <summary>
	/// Throws one out from a tower to where it will lie.
	/// </summary>
	internal static void Drop( GameModel.Projectile model, Vector3 from, Vector3 to )
	{
		if ( !Networking.IsHost ) return;
		var thrown = new GameObject( false, model.Id ?? "Collectable" ) { WorldPosition = from, NetworkMode = NetworkMode.Object };
		thrown.Flags |= GameObjectFlags.NotSaved;
		thrown.Tags.Add( "removable" );
		var trigger = thrown.AddComponent<SphereCollider>();
		trigger.IsTrigger = true;
		trigger.Radius = model.Collects * BloonsTD6Mount.Scale;
		var collectable = thrown.AddComponent<Collectable>();
		collectable.Art = model.Display;
		collectable.Worth = model.Cash;
		collectable.From = from;
		collectable.To = to;
		collectable.lasts = model.Age > GameModel.Projectile.Brief ? model.Age : Lies;
		collectable.sounds = model.Sounds.Where( s => s.When == GameModel.When.Spent ).SelectMany( s => s.Takes ).ToArray();
		thrown.Enabled = true;
		thrown.NetworkSpawn( true, null );
	}

	protected override void OnStart() => made = 0;

	protected override void OnUpdate()
	{
		if ( dressed != Art )
		{
			dressed = Art;
			picture?.Destroy();
			picture = null;
			if ( BloonsTD6Mount.ModelOf( Art ) is { } path && Model.Load( path ) is { IsError: false } drawn )
			{
				picture = new GameObject( GameObject, true, "Model" );
				picture.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				UnityMotionPlayer.Draw( picture, drawn );
				picture.AddComponent<FaceCamera>();
				// It lies on the ground, not half in it.
				picture.LocalPosition = Vector3.Up * (MathF.Max( drawn.Bounds.Size.x, MathF.Max( drawn.Bounds.Size.y, drawn.Bounds.Size.z ) ) / 2);
			}
			else picture = GameEffect.Make( Art, GameObject );
		}

		// It goes up and over to where it lies.
		float along = Math.Clamp( made / Lands, 0, 1 );
		WorldPosition = Vector3.Lerp( From, To, along ) + Vector3.Up * (4 * along * (1 - along) * Hops * BloonsTD6Mount.Scale);
		if ( Networking.IsHost && made > lasts ) GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	static void Taken( Vector3 position ) => Sounds.Play( Sounds.Cash, position );

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || made < Lands || !other.IsValid() || other.GameObject.Root.GetComponent<PlayerController>() is null ) return;
		if ( sounds.Length > 0 ) Projectile.Heard( sounds[Game.Random.Next( sounds.Length )], WorldPosition );
		else Taken( WorldPosition );
		BloonSpawner.Earn( Scene, Worth );
		GameObject.Destroy();
	}
}
