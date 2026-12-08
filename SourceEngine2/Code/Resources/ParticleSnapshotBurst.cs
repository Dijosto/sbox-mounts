using Sandbox;
using Sandbox.Mounting;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSnapshotBurst : ParticleEmitter, Component.ITemporaryEffect
{
	[Property] public string SnapshotPath { get; set; }
	[RequireComponent] public ParticleEffect Effect { get; set; }
	CompiledParticleSnapshot snapshot;
	int due, claimed, emitted;

	protected override void OnEnabled()
	{
		snapshot = ParticleSnapshotInitializer.Load( SnapshotPath );
		base.OnEnabled();
		Effect.OnPreStep += ReleaseRows;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= ReleaseRows;
		base.OnDisabled();
		snapshot = null;
	}

	// The base emitter starts each burst, including after ResetEmitters.
	protected override void OnBurst()
	{
		due = claimed = emitted = 0;
		GetComponent<ParticleSnapshotInitializer>()?.ResetRows();
	}

	bool Component.ITemporaryEffect.IsActive => snapshot is not null && (time == 0 || claimed < snapshot.Count);

	void ReleaseRows( float delta )
	{
		if ( snapshot is null || claimed == snapshot.Count || delta <= 0 ) return;
		var times = snapshot.GetScalars( "creation_time" );
		float elapsed = time - EvaluatedDelay;
		// Source rows are consumed in file order, including snapshots with nonmonotonic times.
		while ( due < times.Length && times[due] <= elapsed ) due++;
		int count = Math.Min( due - claimed, Effect.MaxParticles );
		claimed += count;
		count = Math.Min( count, Effect.MaxParticles - Effect.ParticleCount );
		for ( int i = 0; i < count; i++ ) EmitRow( Effect, times[emitted] );
	}

	public override bool Emit( ParticleEffect target )
	{
		if ( snapshot is null || emitted >= claimed || target.IsFull ) return false;
		EmitRow( target, snapshot.GetScalars( "creation_time" )[emitted] );
		return true;
	}

	void EmitRow( ParticleEffect target, float creation )
	{
		var p = target.Emit( WorldPosition, (float)emitted++ / snapshot.Count );
		p.Age = Math.Max( 0, time - EvaluatedDelay - creation );
		p.BornTime -= p.Age;
		p.DeathTime -= p.Age;
	}
}
