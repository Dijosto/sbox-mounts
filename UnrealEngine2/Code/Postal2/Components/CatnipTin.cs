using Sandbox;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed class CatnipTin : Component
{
	[Property] public Model Dish { get; set; }
	[Property] public Model Lid { get; set; }
	[Property] public GameObject Puff { get; set; }
	[Property] public float NoticeRadius { get; set; }
	[Property] public int NoticeInterval { get; set; }
	[Property] public float LidSpeed { get; set; }
	[Property] public float LidLift { get; set; }
	[Property] public float LidSpin { get; set; }
	TimeUntil nextNotice;
	bool opened;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || nextNotice > 0 || !GetComponent<Rigidbody>().Sleeping ) return;
		nextNotice = NoticeInterval;
		foreach ( var pawn in Scene.GetAllComponents<MountedPawn>() )
			if ( pawn.Cat.IsValid() && pawn.WorldPosition.DistanceSquared( WorldPosition ) <= NoticeRadius * NoticeRadius )
				pawn.NoticeCatnip( this );
	}

	internal bool TryOpen()
	{
		if ( opened ) return false;
		opened = true;
		var dish = new GameObject( true, "Open catnip tin" ) { WorldTransform = WorldTransform };
		dish.AddComponent<ModelRenderer>().Model = Dish;
		if ( Puff.IsValid() ) Puff.Clone( WorldTransform, dish );
		dish.NetworkSpawn();

		var lid = new GameObject( true, "Catnip tin lid" ) { WorldTransform = WorldTransform };
		lid.AddComponent<ModelRenderer>().Model = Lid;
		var collider = lid.AddComponent<BoxCollider>();
		collider.Center = Lid.Bounds.Center;
		collider.Scale = Lid.Bounds.Size;
		var velocity = Vector3.Random.Normal * LidSpeed;
		var body = lid.AddComponent<Rigidbody>();
		body.AngularVelocity = new( Game.Random.Float( LidSpin ), Game.Random.Float( LidSpin ), LidSpin );
		body.Velocity = velocity.WithZ( System.MathF.Abs( velocity.z ) + LidLift );
		lid.NetworkSpawn();
		GameObject.Destroy();
		return true;
	}
}
