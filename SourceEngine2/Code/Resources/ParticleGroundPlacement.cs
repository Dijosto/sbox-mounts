using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleGroundPlacement : ParticlePositionOffset
{
	[Property] public float TraceLength { get; set; }

	[Property] public float GroundOffset { get; set; }
	[Property] public bool StaticOnly { get; set; } = true;
	[Property] public bool KillOnMiss { get; set; }
	[Property] public bool SetNormal { get; set; }
	[Property] public string CollisionGroup { get; set; }

	internal static Func<GameObject, ParticleGroundPlacement> Read( Dictionary<string, object> op )
	{
		if ( op.Keys.Any( key => key is not ("_class" or "m_flMaxTraceLength" or "m_nTraceSet" or "m_flOffset"
			or "m_bKill" or "m_bSetNormal" or "m_CollisionGroupName") )
			|| op.GetValueOrDefault( "m_nTraceSet" ) is not (null or "PARTICLE_TRACE_SET_STATIC")
			|| op.GetValueOrDefault( "m_CollisionGroupName" ) is not (null or "NONE" or "DEBRIS")
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flMaxTraceLength" ) ?? 128, out var length ) || !float.IsFinite( length ) || length < 0
			|| !ParticleLiteral.Scalar( op.GetValueOrDefault( "m_flOffset" ) ?? 0, out var offset ) || !float.IsFinite( offset ) ) return null;

		return go =>
		{
			var placement = go.AddComponent<ParticleGroundPlacement>();
			placement.TraceLength = length;
			placement.GroundOffset = offset;
			placement.StaticOnly = op.GetValueOrDefault( "m_nTraceSet" ) is "PARTICLE_TRACE_SET_STATIC";
			placement.KillOnMiss = op.GetValueOrDefault( "m_bKill" ) is true;
			placement.SetNormal = op.GetValueOrDefault( "m_bSetNormal" ) is true;
			placement.CollisionGroup = op.GetValueOrDefault( "m_CollisionGroupName" ) is "DEBRIS" ? "debris" : null;
			return placement;
		};
	}

	protected override void Initialize( Particle particle )
	{
		base.Initialize( particle );
		var end = particle.Position + Vector3.Down * TraceLength;
		var trace = Scene.Trace.Ray( particle.Position, end );
		if ( StaticOnly ) trace = trace.IgnoreDynamic().IgnoreKeyframed();
		if ( CollisionGroup is not null ) trace = trace.WithCollisionRules( CollisionGroup );
		var hit = trace.Run();
		if ( !hit.Hit && KillOnMiss )
		{
			particle.Kill();
			return;
		}

		var position = (hit.Hit ? hit.EndPosition : end) + Vector3.Up * GroundOffset;
		particle.StartPosition += position - particle.Position;
		particle.Position = position;
		if ( SetNormal ) particle.Set( "SourceEngine2.Normal", hit.Normal );
	}
}
