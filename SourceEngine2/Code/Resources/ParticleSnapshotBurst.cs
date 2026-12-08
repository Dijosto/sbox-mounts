using Sandbox;
using Sandbox.Mounting;
using System;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSnapshotBurst : ParticleEmitter, Component.ITemporaryEffect
{
	[Property] public int SnapshotControlPoint { get; set; }
	/// <summary>Mounted snapshot for this burst. An unassigned path reads from the control point.</summary>
	[Property] public string SnapshotPath { get; set; }
	[RequireComponent] public ParticleEffect Effect { get; set; }
	CompiledParticleSnapshot snapshot;
	int due, claimed, emitted;
	bool timed;

	protected override void OnEnabled()
	{
		var path = SnapshotPath ?? Components.GetInAncestorsOrSelf<ParticleControlPoints>()?.Find( SnapshotControlPoint )?.SnapshotPath;
		snapshot = ParticleSnapshotInitializer.Load( path );
		timed = snapshot is not null && !snapshot.GetScalars( "creation_time" ).IsEmpty;
		base.OnEnabled();
		if ( timed ) Effect.OnPreStep += ReleaseRows;
	}

	protected override void OnDisabled()
	{
		Effect.OnPreStep -= ReleaseRows;
		base.OnDisabled();
		snapshot = null;
	}

	protected override int GetBurstCount() => snapshot?.Count ?? 0;

	// The base emitter starts each burst, including after ResetEmitters.
	protected override void OnBurst()
	{
		due = claimed = emitted = 0;
		GetComponent<ParticleSnapshotInitializer>()?.ResetRows();
		if ( !timed )
		{
			claimed = snapshot.Count;
			base.OnBurst();
		}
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
		if ( timed ) EmitRow( target, snapshot.GetScalars( "creation_time" )[emitted] );
		else target.Emit( WorldPosition, (float)emitted++ / snapshot.Count );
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
