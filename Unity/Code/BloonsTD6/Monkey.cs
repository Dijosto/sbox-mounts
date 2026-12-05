using Sandbox;
using System;
using System.Linq;

namespace Unity.BloonsTD6;

/// <summary>
/// A monkey. It stands where it is put and pops the bloon furthest along that comes within its range.
/// </summary>
[Title( "Monkey" ), Category( "Bloons TD 6" ), Icon( "pets" )]
public sealed class Monkey : Component
{
	[Property] public string Kind { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>
	/// How high up the monkey throws from.
	/// </summary>
	[Property] public float ThrowHeight { get; set; }

	internal MonkeyKind Definition => definition ??= MonkeyKind.Find( Kind );
	MonkeyKind definition;
	TimeUntil ready;
	string idle, attack;
	bool attacking;

	protected override void OnStart()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } model ) return;
		var names = Enumerable.Range( 0, model.AnimationCount ).Select( model.GetAnimationName ).ToArray();
		bool Has( string name, string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );
		attack = names.FirstOrDefault( n => Has( n, "Attack" ) && !Has( n, "Idle" ) );
		idle = names.FirstOrDefault( n => Has( n, "Idle" ) && !Has( n, "Attack" ) ) ?? names.FirstOrDefault( n => Has( n, "Idle" ) );
		Renderer.UseAnimGraph = false;
		Rest();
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
		if ( attacking && Renderer.IsValid() && Renderer.Sequence.IsFinished ) Rest();
		if ( !Networking.IsHost || Definition is null || !ready ) return;

		var from = WorldPosition + Vector3.Up * ThrowHeight;
		float range = Definition.Range == float.MaxValue ? float.MaxValue : Definition.Range * BloonsTD6Mount.Scale;
		Bloon target = null;
		foreach ( var bloon in Scene.GetAll<Bloon>() )
		{
			if ( bloon.Definition is not { } kind || (kind.Camo && !Definition.SeesCamo) || !bloon.Track.IsValid() ) continue;
			if ( bloon.WorldPosition.WithZ( 0 ).Distance( from.WithZ( 0 ) ) > range + bloon.Radius ) continue;
			if ( target is null || bloon.Travelled > target.Travelled ) target = bloon;
		}
		if ( target is null ) return;

		ready = Definition.Interval;
		var aim = (target.WorldPosition - from).Normal;
		if ( Definition.Spread < 360 ) WorldRotation = Rotation.LookAt( aim.WithZ( 0 ) );
		Attacked();

		if ( Definition.Projectile is null )
		{
			target.Hurt( Definition.Damage, Definition.Kind );
			return;
		}
		for ( int i = 0; i < Definition.Count; i++ )
		{
			// A ring of projectiles goes all round; fewer fan out about the aim.
			float turn = Definition.Spread >= 360 ? Definition.Spread * i / Definition.Count
				: Definition.Count > 1 ? Definition.Spread * (i / (Definition.Count - 1f) - 0.5f) : 0;
			var heading = Definition.Spread >= 360 ? Rotation.FromYaw( turn ).Forward : Rotation.FromYaw( turn ) * aim;
			Projectile.Throw( this, from, heading, target );
		}
	}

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
