using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticleRingWave : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public Angles Orientation { get; set; }
	[Property] public Vector2 RadialSpeed { get; set; }
	[Property] public bool HorizontalSpeed { get; set; }

	[Property] public ParticleVector3? PositionOffset { get; set; }
	[Property] public bool LocalOffset { get; set; }
	[Property] public int OffsetControlPoint { get; set; }
	ParticleControlPoints inputs;

	protected override void OnEnabled()
	{
		if ( LocalOffset ) inputs = Components.GetInAncestorsOrSelf<ParticleControlPoints>();
		Effect.OnParticleCreated += Initialize;
	}
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle )
	{
		var position = particle.Position;
		if ( Orientation != Angles.Zero )
		{
			var transform = WorldTransform;
			position = transform.PointToWorld( Orientation.ToRotation() * transform.PointToLocal( position ) );
			particle.Position = particle.StartPosition = position;
		}

		var outward = (position - WorldPosition).Normal;
		if ( HorizontalSpeed ) outward.z = 0;
		var speed = RadialSpeed.x == RadialSpeed.y ? RadialSpeed.x : Game.Random.Float( RadialSpeed.x, RadialSpeed.y );
		particle.Velocity += outward * speed;

		if ( PositionOffset is { } offset )
			ParticlePositionOffset.Apply( particle, offset, LocalOffset ? ParticleControlPoints.Axes( inputs, OffsetControlPoint, WorldRotation ) : Rotation.Identity );
	}

	internal sealed class Definition
	{
		float radius, thickness, pitch, yaw, roll, minimum, maximum;
		bool horizontal = true;

		internal static Definition Read( Dictionary<string, object> entry )
		{
			var ring = new Definition();
			foreach ( var (key, value) in entry )
			{
				switch ( key )
				{
					case "_class": break;
					case "m_flInitialRadius" when Scalar( value, out ring.radius ): break;
					case "m_flThickness" when Scalar( value, out ring.thickness ): break;
					case "m_flPitch" when Scalar( value, out ring.pitch ): break;
					case "m_flYaw" when Scalar( value, out ring.yaw ): break;
					case "m_flRoll" when Scalar( value, out ring.roll ): break;
					case "m_flInitialSpeedMin" when Scalar( value, out ring.minimum ): break;
					case "m_flInitialSpeedMax" when Scalar( value, out ring.maximum ): break;
					case "m_bXYVelocityOnly" when value is bool xy: ring.horizontal = xy; break;
					case "m_bEvenDistribution" when value is false: break;
					default: return null;
				}
			}

			return ring.thickness >= 0 && ring.minimum <= ring.maximum ? ring : null;
		}

		static bool Scalar( object input, out float value ) => ParticleLiteral.Scalar( input, out value ) && float.IsFinite( value );

		internal ParticleRingEmitter Create( GameObject go, bool move, ParticleVector3? offset, bool localOffset, int offsetControlPoint )
		{
			var emitter = go.AddComponent<ParticleRingEmitter>();
			emitter.Radius = radius;
			emitter.Thickness = thickness;
			var orientation = new Angles( pitch, yaw, roll );
			if ( offset.HasValue || orientation != Angles.Zero || move && (minimum != 0 || maximum != 0) )
			{
				var wave = go.AddComponent<ParticleRingWave>();
				wave.Orientation = orientation;
				wave.PositionOffset = offset;
				wave.LocalOffset = localOffset;
				wave.OffsetControlPoint = offsetControlPoint;
				wave.HorizontalSpeed = horizontal;
				wave.RadialSpeed = move ? new Vector2( minimum, maximum ) : Vector2.Zero;
			}
			return emitter;
		}
	}
}
