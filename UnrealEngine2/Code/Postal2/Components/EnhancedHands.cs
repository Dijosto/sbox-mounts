using Sandbox;
using Sandbox.Physics;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class EnhancedHands : Hands
{
	[Property] public float Reach { get; set; }
	[Property] public float HoldDistance { get; set; }
	[Property] public float ThrowStrength { get; set; }
	[Property] public float ThrowDuration { get; set; }

	Rigidbody held, thrown;
	PhysicsBody anchor;
	Sandbox.Physics.ControlJoint joint;
	Vector3 throwDirection;
	TimeSince chargeTime;
	TimeUntil throwEnd;
	bool charging;

	public override void PrimaryAttack()
	{
		if ( Networking.IsActive ) { base.PrimaryAttack(); return; }
		if ( charging ) return;
		if ( joint is not null ) { Release(); return; }

		var hit = BulletTrace( AimRay, Reach, 0 ).Run();
		var body = hit.GameObject?.GetComponentInParent<Rigidbody>();
		if ( !body.IsValid() || !body.MotionEnabled || body.Joints.Count > 0
			|| body.GetComponentInParent<Prop>()?.IsExplosive == true ) return;

		held = body;
		var physics = body.PhysicsBody;
		anchor = new PhysicsBody( physics.World ) { BodyType = PhysicsBodyType.Keyframed, Position = physics.MassCenter };
		joint = PhysicsJoint.CreateControl( new PhysicsPoint( anchor ), new PhysicsPoint( physics, physics.LocalMassCenter ) );
		joint.LinearSpring = new PhysicsSpring( 12, 1, physics.Mass * ThrowStrength );
	}

	public override bool CanSecondaryAttack() => Networking.IsActive ? base.CanSecondaryAttack() : held.IsValid() && !charging;
	public override void SecondaryAttack()
	{
		if ( Networking.IsActive ) { base.SecondaryAttack(); return; }
		if ( !held.IsValid() || charging ) return;
		charging = true;
		chargeTime = 0;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( joint is not null )
		{
			if ( !held.IsValid() || !IsActive || !IsHeld ) Release();
			else
			{
				anchor.Position = AimRay.Position + AimRay.Forward * HoldDistance;
				if ( charging && (chargeTime >= 1 || !Input.Down( "attack2" )) )
				{
					thrown = held;
					throwDirection = AimRay.Forward;
					throwEnd = ThrowDuration;
					float charge = ((float)chargeTime).Clamp( 0, 1 );
					thrown.ApplyImpulse( throwDirection * ThrowStrength * (charge > 0 ? 2 * charge : 1) );
					Release();
				}
			}
		}
		if ( thrown.IsValid() && throwEnd > 0 )
			thrown.ApplyForce( throwDirection * ThrowStrength * thrown.PhysicsBody.Mass );
		else thrown = null;
	}

	void Release()
	{
		joint?.Remove();
		joint = null;
		anchor?.Remove();
		anchor = null;
		held = null;
		charging = false;
	}

	protected override void OnHolstered()
	{
		Release();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		Release();
		base.OnDestroy();
	}
}
