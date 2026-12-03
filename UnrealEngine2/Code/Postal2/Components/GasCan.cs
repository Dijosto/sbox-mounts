using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GasCan : MatchWeapon
{
	[Property] public float PrepTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float DrainRate { get; set; }
	[Property] public Rotation Nozzle { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public GameObject StreamPrefab { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	public enum Phase : byte { Idle, Raising, Pouring }
	[Sync] Phase phase { get; set; }
	TimeUntil raised;
	float fuel;
	Phase presented;
	GameObject stream;
	ParticleEffect[] layers;

	public override bool CanPrimaryAttack() => phase == Phase.Idle && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => phase == Phase.Idle && base.CanSecondaryAttack();
	public override void SecondaryAttack() => StrikeMatch( false );

	public override void PrimaryAttack()
	{
		phase = Phase.Raising;
		raised = PrepTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
	}

	protected override void Think()
	{
		if ( phase == Phase.Raising && raised <= 0 ) phase = Phase.Pouring;
		else if ( phase == Phase.Pouring && (!Input.Down( "attack1" ) || !HasPrimaryAmmo()) )
		{
			phase = Phase.Idle;
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			SetNextFire( EndTime );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var active = IsActive ? phase : Phase.Idle;
		if ( !Application.IsDedicatedServer )
		{
			if ( active != presented )
			{
				if ( active == Phase.Raising ) GameObject.PlaySound( StartSound );
				if ( active == Phase.Idle && IsActive ) GameObject.PlaySound( EndSound );
				Loop.Enabled = active == Phase.Pouring;
				if ( active != Phase.Pouring ) StopStream();
				presented = active;
			}
			if ( active == Phase.Pouring )
			{
				var aim = AimRay;
				var rotation = Rotation.From( Rotation.LookAt( aim.Forward ).Angles() + Nozzle.Angles() );
				var position = aim.Position + rotation * Offset;
				if ( !stream.IsValid() )
				{
					stream = StreamPrefab.Clone( position );
					layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
				}
				stream.WorldPosition = position;
				var motion = Holder is PlayerController player ? player.Velocity : Vector3.Zero;
				FluidPour.SetVelocity( layers, FluidPour.Velocity( rotation.Forward, motion, Speed, Lift ), 0 );
			}
		}
		if ( !Networking.IsHost || active != Phase.Pouring ) return;
		fuel -= DrainRate * Time.Delta;
		if ( fuel < 0 && TakePrimaryAmmo() ) fuel++;
	}

	void StopStream()
	{
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.AddComponent<TemporaryEffect>();
		stream = null;
		layers = null;
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) phase = Phase.Idle;
		StopStream();
		Loop.Enabled = false;
		presented = Phase.Idle;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopStream();
		base.OnDestroy();
	}
}
