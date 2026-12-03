using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class LostDogPhoto : BystanderRequest
{
	[Property] public float AskTime { get; set; }
	[Property] public Vector2 EndDelay { get; set; }
	[Property] public SoundFile[] Reactions { get; set; }

	readonly Dictionary<Guid, bool> answered = new();
	int responses;
	bool repeat;
	BaseNpc listener;
	TimeUntil ready, check, listenUntil;
	bool waiting, lowering;

	public override bool CanPrimaryAttack() => !waiting && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		Request( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Request( Vector3 forward )
	{
		if ( !IsActive || !IsHeld || ready > 0 || waiting || !(forward.LengthSquared is > 0.99f and < 1.01f) ) return;
		listener = FindListener( forward );
		waiting = listener.IsValid();
		repeat = waiting && !answered.TryAdd( listener.Id, false );
		int line = Math.Min( responses, Lines.Length / 2 - 1 ) * 2 + Game.Random.Int( 0, 1 );
		ready = PrimaryDelay;
		check = AskTime + 0.1f;
		listenUntil = Lines[line].Duration + 0.3f;
		Show( line, waiting );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show( int line, bool wait )
	{
		waiting = wait;
		if ( Application.IsDedicatedServer ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "photo_wait", wait );
		PlayRequest( line, 1 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !waiting || check > 0 ) return;
		if ( lowering )
		{
			ready = PrimaryDelay - AskTime;
			// The last two replies are reserved for asking the same bystander again.
			Lower( repeat ? Game.Random.Int( Reactions.Length - 2, Reactions.Length - 1 )
				: responses == 0 ? 6 : Math.Min( responses - 1, 6 ) );
			waiting = lowering = false;
			return;
		}
		bool listening = PaysAttention( listener, AimRay );
		if ( listenUntil > 0 && listening )
		{
			check = 0.1f;
			return;
		}

		if ( listening && !answered[listener.Id] )
		{
			answered[listener.Id] = true;
			responses++;
		}
		listener = null;
		lowering = true;
		check = Game.Random.Float( EndDelay.x, EndDelay.y );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Lower( int reaction )
	{
		waiting = false;
		if ( !IsProxy ) SetNextFire( PrimaryDelay - AskTime );
		if ( Application.IsDedicatedServer ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "photo_wait", false );
		if ( Sound.PlayFile( Reactions[reaction] ) is { } voice && voice.IsValid() ) voice.Position = AimRay.Position;
	}

	protected override void OnHolstered()
	{
		waiting = lowering = false;
		listener = null;
		base.OnHolstered();
	}
}
