using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleWorldContact : ParticleController
{
	[Property] public Vector3 TraceOffset { get; set; }
	[Property] public float RadiusScale { get; set; } = 1;
	[Property] public ParticleFloat Slide { get; set; }
	[Property] public ParticleFloat Bounce { get; set; }
	[Property] public float Scatter { get; set; }
	[Property] public bool DecayBounce { get; set; }
	[Property] public float StopSpeed { get; set; }
	[Property] public bool SetNormal { get; set; }

	readonly record struct Sample( Line Ray, Vector3 Position, Vector3 Normal );
	readonly Sample[] planes = new Sample[26];
	Vector3 origin;
	float step;
	bool sampled;
	bool alignSprite;

	internal static Action<GameObject> Read( Dictionary<string, object> op )
	{
		if ( op.GetValueOrDefault( "_class" ) is not "C_OP_WorldTraceConstraint"
			|| op.GetValueOrDefault( "m_nCollisionMode" ) is not "COLLISION_MODE_USE_NEAREST_TRACE"
			|| op.GetValueOrDefault( "m_nCollisionModeMin" ) is not (null or "COLLISION_MODE_USE_NEAREST_TRACE")
			|| op.GetValueOrDefault( "m_bWorldOnly" ) is not true || op.GetValueOrDefault( "m_CollisionGroupName" ) is not "DEBRIS"
			|| op.GetValueOrDefault( "m_nStickOnCollisionField" ) is not ("30" or "17")
			|| op.Keys.Any( k => k is not ("_class" or "m_nCollisionMode" or "m_nCollisionModeMin" or "m_bWorldOnly" or "m_CollisionGroupName"
				or "m_nStickOnCollisionField" or "m_flBounceAmount" or "m_flRandomDirScale" or "m_bDecayBounce" or "m_flRadiusScale" or "m_vecCpOffset" or "m_bSetNormal" or "m_flSlideAmount" or "m_flStopSpeed") )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flRadiusScale" ) ?? 1, out var radius )
			|| !ParticleLiteral.RemappedScalar( op.GetValueOrDefault( "m_flBounceAmount" ) ?? 0, 3, out var bounce )
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flRandomDirScale" ) ?? 0, out var scatter )
			|| !ParticleLiteral.RemappedScalar( op.GetValueOrDefault( "m_flSlideAmount" ) ?? 0, 3, out var slide )
			|| !ParticleLiteral.RemappedScalar( op.GetValueOrDefault( "m_flStopSpeed" ) ?? 0, 3, out var stop ) || !stop.IsConstant
			|| !ParticleLiteral.Vector( op.GetValueOrDefault( "m_vecCpOffset" ), out var offset ) ) return null;
		bool decayBounce = op.GetValueOrDefault( "m_bDecayBounce" ) is true;
		bool normal = op.GetValueOrDefault( "m_bSetNormal" ) is true;
		return go =>
		{
			var contact = go.AddComponent<ParticleWorldContact>();
			contact.RadiusScale = radius;
			contact.TraceOffset = offset;
			contact.SetNormal = normal;
			contact.Slide = slide;
			contact.Bounce = bounce;
			contact.Scatter = scatter;
			contact.DecayBounce = decayBounce;
			contact.StopSpeed = stop.ConstantValue;
		};
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		sampled = false;
		alignSprite = Components.Get<ParticleSpriteNormal>( true ) is not null;
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled()
	{
		if ( ParticleEffect is not null ) ParticleEffect.OnParticleCreated -= Initialize;
		base.OnDisabled();
	}

	void Initialize( Particle p ) => p.AddListener( new Contact( this, p.Position ), this );

	protected override void OnBeforeStep( float delta )
	{
		step = delta;
		var start = WorldPosition + TraceOffset;
		if ( ParticleEffect.ParticleCount == 0 || (sampled && (start - origin).LengthSquared < 25) ) return;
		origin = start;
		sampled = true;
		int i = 0;
		for ( int x = -1; x <= 1; ++x )
		for ( int y = -1; y <= 1; ++y )
		for ( int z = -1; z <= 1; ++z )
		{
			if ( x != 0 || y != 0 || z != 0 )
				planes[i++] = Trace( start, start + new Vector3( x, y, z ) * 1000 );
		}
	}

	Sample Trace( Vector3 start, Vector3 end )
	{
		var hit = Scene.Trace.Ray( start, end ).IgnoreDynamic().IgnoreKeyframed().WithCollisionRules( "debris" ).Run();
		return new( new Line( start, end ), hit.EndPosition, hit.Hit ? hit.Normal : Vector3.Zero );
	}

	Sample NearestPlane( Vector3 start, Vector3 end )
	{
		// Keep missed rays in the search. A nearby clear ray means open space.
		float best = 24 * 24;
		Sample? nearest = null;
		if ( sampled )
		{
			foreach ( var plane in planes )
			{
				float distance = Math.Max( (start - plane.Ray.ClosestPoint( start )).LengthSquared, (end - plane.Ray.ClosestPoint( end )).LengthSquared );
				if ( distance > best ) continue;
				best = distance;
				nearest = plane;
			}
		}
		if ( nearest.HasValue ) return nearest.Value;
		var travel = end - start;
		return Trace( start, start + travel * Math.Max( 5, 300 / (travel.Length + 0.01f) ) );
	}

	sealed class Contact( ParticleWorldContact source, Vector3 previous ) : Particle.BaseListener
	{
		bool stuck;
		public override void OnEnabled( Particle p ) { }
		public override void OnDisabled( Particle p ) { }
		public override void OnUpdate( Particle p, float delta )
		{
			var travel = p.Position - previous;
			if ( !stuck && travel.LengthSquared > 0 )
			{
				float radius = p.Size.x * 0.5f;
				var end = p.Position + travel.Normal * (radius * source.RadiusScale);
				var plane = source.NearestPlane( previous, end );
				float before = (previous - plane.Position).Dot( plane.Normal );
				float after = (end - plane.Position).Dot( plane.Normal );
				if ( before >= 0 && after < 0 )
				{
					float fraction = before / (before - after);
					previous += travel * fraction;
					if ( source.SetNormal )
					{
						p.Set( "SourceEngine2.Normal", plane.Normal );
						if ( source.alignSprite ) ParticleSpriteNormal.Align( p, plane.Normal );
					}
					float slide = source.Slide.Evaluate( radius, 0 );
					var reflected = Vector3.Zero;
					float bounce = source.Bounce.Evaluate( radius, 0 );
					if ( bounce != 0 && source.step > 0 )
					{
						var direction = travel.Normal;
						reflected = direction - 2 * direction.Dot( plane.Normal ) * plane.Normal;
						if ( source.Scatter > 0 )
							reflected = (reflected + Random.Shared.VectorInSphere( source.Scatter )).Normal;
						reflected *= bounce * (source.DecayBounce ? travel.Length : 1);
					}
					p.Velocity = Vector3.VectorPlaneProject( p.Velocity, plane.Normal ) * slide;
					if ( source.step > 0 ) p.Velocity += reflected / source.step;
					stuck = p.Velocity.LengthSquared <= source.StopSpeed * source.StopSpeed;
					if ( !stuck )
					{
						var remaining = Vector3.VectorPlaneProject( travel, plane.Normal );
						p.Position = previous + (remaining * slide + reflected) * (1 - fraction);
					}
				}
			}
			if ( stuck )
			{
				p.Position = previous;
				p.Velocity = Vector3.Zero;
			}
			else previous = p.Position;
		}
	}
}
