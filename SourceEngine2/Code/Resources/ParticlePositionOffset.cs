using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public sealed class ParticlePositionOffset : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public ParticleVector3 Offset { get; set; }
	[Property] public bool LocalSpace { get; set; }

	internal static bool TryRead( Dictionary<string, object> entry, out ParticleVector3 offset, out bool localSpace )
	{
		Vector3 min = default, max = default;
		localSpace = false;
		offset = default;
		foreach ( var (key, parameter) in entry )
		{
			if ( key == "_class" ) continue;
			if ( key == "m_OffsetMin" && ParticleLiteral.Vector( parameter, out min ) ) continue;
			if ( key == "m_OffsetMax" && ParticleLiteral.Vector( parameter, out max ) ) continue;
			if ( key == "m_bLocalCoords" && parameter is bool local ) { localSpace = local; continue; }
			return false;
		}
		offset = new ParticleVector3 { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
		return true;
	}

	protected override void OnEnabled() => Effect.OnParticleCreated += Initialize;
	protected override void OnDisabled() => Effect.OnParticleCreated -= Initialize;

	void Initialize( Particle particle ) => Apply( particle, Offset, LocalSpace ? WorldRotation : Rotation.Identity );

	internal static void Apply( Particle particle, ParticleVector3 range, Rotation rotation )
	{
		var offset = rotation * range.Evaluate( particle, 2731 );
		particle.Position += offset;
		particle.StartPosition += offset;
	}
}
