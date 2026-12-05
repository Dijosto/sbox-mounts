using Sandbox;
using Sandbox.Npcs;
using System;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A monkey. It stands where it is put and pops the bloon furthest along that comes within its range.
/// Nothing hurts it, as nothing does in the game.
/// </summary>
[Title( "Monkey" ), Category( "Bloons TD 6" ), Icon( "pets" )]
public sealed class Monkey : BaseNpc
{
	public const string MonkeyFaction = "btd6_monkey";

	[Property] public string Kind { get; set; }

	internal MonkeyKind Definition => definition ??= MonkeyKind.Find( Kind );
	MonkeyKind definition;
	TimeUntil ready;
	string idle, attack;
	bool attacking;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Faction = MonkeyFaction;
		base.OnStart();
		if ( !Renderer.IsValid() || Renderer.Model is not { } model ) return;
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		bool Has( string name, string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );
		attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		idle = names.FirstOrDefault( n => Has( n, "Idle" ) && !Has( n, "Attack" ) ) ?? names.FirstOrDefault( n => Has( n, "Idle" ) );
		Renderer.UseAnimGraph = false;
		Rest();
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Bloon.BloonFaction, Disposition.Hostile );
	}

	void Rest()
	{
		attacking = false;
		if ( idle is null ) return;
		Renderer.Sequence.Name = idle;
		Renderer.Sequence.Looping = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( attacking && Renderer.IsValid() && Renderer.Sequence.IsFinished ) Rest();
	}

	protected override void Think()
	{
		if ( Definition is null || !ready ) return;

		var stats = Definition.Stats;
		var from = EyePosition;
		float range = stats.Range * BloonsTD6Mount.Scale;
		Bloon target = null;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Stats is null || (bloon.IsCamo && !Definition.SeesCamo) || !bloon.Track.IsValid() ) continue;
			if ( bloon.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) ) > range + bloon.Radius ) continue;
			if ( target is null || bloon.Travelled > target.Travelled ) target = bloon;
		}
		if ( target is null ) return;

		ready = stats.Interval;
		var aim = (target.WorldPosition - from).Normal;
		float spread = Definition.Spread;
		int count = Definition.Count;
		if ( spread < 360 ) WorldRotation = Rotation.LookAt( aim.WithZ( 0 ) );
		Attacked();

		if ( Definition.Projectile is null )
		{
			target.Hurt( stats.Hit.Damage, stats.Hit.CantPop, GameObject );
			return;
		}
		for ( int i = 0; i < count; i++ )
		{
			// A ring of projectiles goes all round; fewer fan out about the aim.
			float turn = spread >= 360 ? spread * i / count : count > 1 ? spread * (i / (count - 1f) - 0.5f) : 0;
			var heading = spread >= 360 ? Rotation.FromYaw( turn ).Forward : Rotation.FromYaw( turn ) * aim;
			Projectile.Throw( this, from, heading, target );
		}
	}

	protected override void OnDamaging( IDamageable.DamageEvent e ) => e.Cancelled = true;

	protected override GameObject CreateRagdoll() => null;

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Attacked()
	{
		if ( attack is null || !Renderer.IsValid() ) return;
		Renderer.Sequence.Name = attack;
		Renderer.Sequence.Looping = false;
		Renderer.Sequence.Time = 0;
		attacking = true;
	}
}
