using Sandbox;
using Sandbox.Npcs;
using Sandbox.Rendering;
using Sandbox.UI;
using System;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class PetitionClipboard : RequestGesture
{
	[Property] public GameObject HandsWeapon { get; set; }
	[Property] public Vector3 FireOffset { get; set; }
	[Property] public float Reach { get; set; }
	[Property] public float AskRadius { get; set; }
	[Property] public float SignTime { get; set; }
	[Property] public float WriteTime { get; set; }
	[Property] public int Capacity { get; set; }
	[Property] public SoundFile Writing { get; set; }
	[Property] public SpeechLine Thanks { get; set; }
	[Property] public SpeechLine[] Replies { get; set; }
	[Sync( SyncFlags.FromHost )] public int Signatures { get; private set; }

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		float scale = painter.Bounds.Height / 900;
		using var scope = painter.Scope();
		painter.TextStyle = new TextStyle( "Roboto", 20 * scale, Color.White ) { Alignment = TextFlag.RightBottom };
		painter.Text( $"Signatures  {Signatures} / {Capacity}", painter.Bounds.Shrink( 32 * scale ) );
	}

	enum Stage { Idle, Asked, Accepted, Signing, Written, Complete }
	PetitionListener respondent;
	Stage stage;
	BaseNpc listener;
	TimeUntil next;
	TimeUntil nextRequest;

	public override bool CanPrimaryAttack() => Signatures < Capacity && base.CanPrimaryAttack();
	public override void PrimaryAttack()
	{
		SetNextFire( FireTweenDuration + GestureDuration / (1 + SpeedVariation) );
		Request( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Request( Vector3 forward )
	{
		if ( !IsActive || !IsHeld || nextRequest > 0 || next > 0 || stage != Stage.Idle || Signatures >= Capacity || !(forward.LengthSquared is > 0.99f and < 1.01f) ) return;
		var ray = new Ray( AimRay.Position + Rotation.LookAt( forward ) * FireOffset, forward );
		var hit = BulletTrace( ray, Reach, 0 ).Run();
		listener = hit.GameObject?.GetComponentInParent<BaseNpc>();
		if ( !listener.IsValid() || listener.Health <= 0 )
		{
			listener = null;
			float closest = AskRadius;
			foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			{
				float distance = npc.EyePosition.Distance( hit.EndPosition );
				if ( distance >= closest || !PaysAttention( npc, ray ) ) continue;
				listener = npc;
				closest = distance;
			}
		}

		int attempts = 0;
		if ( listener.IsValid() )
		{
			respondent = listener.GameObject.Components.GetOrCreate<PetitionListener>();
			if ( respondent.Speaker.IsValid() && respondent.Speaker.IsActive ) return;
			respondent.Speaker = this;
			attempts = respondent.Requests;
		}
		int line = Math.Clamp( attempts, 0, 2 ) * 2 + Game.Random.Int( 0, 1 );
		float speed = 1 + Game.Random.Float( SpeedVariation );
		ShowRequest( line, speed );
		// Losing the listener ends the conversation while the speaker finishes the line.
		nextRequest = Lines[line].Duration + 1;
		next = MathF.Max( FireTweenDuration + GestureDuration / speed, Lines[line].Duration + (listener.IsValid() ? 0.3f : 1) );
		if ( listener.IsValid() ) stage = Stage.Asked;
	}

	bool PaysAttention( BaseNpc npc, Ray ray )
	{
		if ( !npc.IsValid() || npc.Health <= 0 || npc.GameObject == Attacker ) return false;
		var delta = npc.EyePosition - ray.Position;
		if ( delta.Length > 600 * Units.InchesPerUnit || delta.Normal.Dot( ray.Forward ) <= 0.2f ) return false;
		return !Scene.Trace.Ray( ray.Position, npc.EyePosition ).IgnoreGameObjectHierarchy( Attacker )
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run().Hit;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( hand.IsValid() && handTime <= 0 ) hand.Destroy();
		if ( !Networking.IsHost || stage == Stage.Idle ) return;
		if ( stage == Stage.Complete )
		{
			if ( next <= 0 ) PutAway();
			return;
		}
		if ( !IsActive || !IsHeld || (stage != Stage.Written && !PaysAttention( listener, AimRay )) )
		{
			ResetConversation();
			return;
		}
		if ( next > 0 ) return;
		switch ( stage )
		{
			case Stage.Asked:
				int reply = respondent.Answer( listener, Attacker );
				PlayReply( reply, listener );
				if ( reply != 0 ) ResetConversation();
				else stage = Stage.Accepted;
				next = Replies[reply].Duration * (reply == 0 ? 0.5f : 1);
				break;
			case Stage.Accepted:
				respondent.Requests = -1;
				Sign();
				stage = Stage.Signing;
				next = WriteTime;
				break;
			case Stage.Signing:
				PlayCue( false );
				stage = Stage.Written;
				next = SignTime - WriteTime;
				break;
			case Stage.Written:
				Signatures++;
				PlayCue( true );
				ResetConversation();
				if ( Signatures == Capacity ) stage = Stage.Complete;
				next = Thanks.Duration + 1;
				break;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowRequest( int line, float speed )
	{
		if ( !Application.IsDedicatedServer ) PlayRequest( line, speed );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayReply( int reply, BaseNpc npc )
	{
		if ( Application.IsDedicatedServer || !npc.IsValid() ) return;
		if ( npc.Renderer.IsValid() ) npc.Renderer.SpeakSound( Replies[reply].Sound, 1, 1, npc.GameObject );
		else PlayAt( Replies[reply].Sound, npc.EyePosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Sign() => WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "sign" );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCue( bool thanks ) => PlayAt( thanks ? Thanks.Sound : Writing, AimRay.Position );

	static void PlayAt( SoundFile file, Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sound.PlayFile( file ) is { } handle && handle.IsValid() ) handle.Position = position;
	}

	void ResetConversation()
	{
		if ( respondent.IsValid() && respondent.Speaker == this ) respondent.Speaker = null;
		respondent = null;
		stage = Stage.Idle;
		listener = null;
		next = 0;
	}

	void PutAway()
	{
		var inventory = Inventory;
		if ( !inventory.IsValid() ) return;
		inventory.Remove( this );
		var hands = inventory.Items.FirstOrDefault( item => item is Hands ) ?? inventory.Pickup( HandsWeapon );
		if ( hands.IsValid() ) inventory.Switch( hands );
	}

	protected override bool OnDrop() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( Networking.IsHost && Signatures >= Capacity ) stage = Stage.Complete;
	}

	protected override void OnHolstered()
	{
		ResetConversation();
		base.OnHolstered();
	}
}
