using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Urethra : Weapon
{
	[Property] public float PrepareTime { get; set; }
	[Property] public float CycleTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float DrainRate { get; set; }
	[Property] public float RechargeRate { get; set; }
	[Property] public float Height { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public float Variance { get; set; }
	[Property] public GameObject StreamPrefab { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	[Sync] bool streaming { get; set; }
	TimeUntil? transition;
	float remainder;
	GameObject stream;
	ParticleEffect[] layers;
	SoundHandle intro;

	public override bool CanPrimaryAttack() => transition is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		transition = PrepareTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( transition is not { } remaining || remaining > 0 ) return;
		if ( streaming && (!Input.Down( "attack1" ) || !HasPrimaryAmmo()) )
		{
			streaming = false;
			transition = null;
			SetNextFire( EndTime );
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			return;
		}
		streaming = true;
		transition = CycleTime;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		bool active = IsActive && streaming;
		if ( !Application.IsDedicatedServer )
		{
			if ( active ) UpdateStream();
			else if ( stream.IsValid() )
			{
				StopStream();
				if ( IsActive ) GameObject.PlaySound( EndSound );
			}
		}
		if ( !Networking.IsHost || !IsHeld ) return;
		remainder += Time.Delta * (active ? -DrainRate : RechargeRate);
		if ( active && remainder < 0 && TakePrimaryAmmo() ) remainder++;
		else if ( !active && remainder > 1 )
		{
			remainder--;
			Inventory.GiveAmmo( PrimaryAmmoType, 1 );
		}
	}

	void UpdateStream()
	{
		var aim = AimRay;
		var up = Rotation.LookAt( aim.Forward ).Up;
		float pitchScale = System.MathF.Max( 0.1f, up.z );
		var position = aim.Position + new Vector3( up.x * pitchScale, up.y * pitchScale, up.z ) * Height;
		if ( !stream.IsValid() )
		{
			stream = StreamPrefab.Clone( position );
			layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
			intro = GameObject.PlaySound( StartSound );
		}
		Loop.Enabled = intro is not { IsPlaying: true };
		stream.WorldPosition = position;
		var motion = Holder is PlayerController player ? player.Velocity : Vector3.Zero;
		FluidPour.SetVelocity( layers, FluidPour.Velocity( aim.Forward, motion, Speed, Lift ), Variance );
	}

	void StopStream()
	{
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.AddComponent<TemporaryEffect>();
		stream = null;
		layers = null;
		Loop.Enabled = false;
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) streaming = false;
		transition = null;
		StopStream();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopStream();
		base.OnDestroy();
	}
}
