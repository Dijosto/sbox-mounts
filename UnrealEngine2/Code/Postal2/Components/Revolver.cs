using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Revolver : Firearm, Component.IDamageable.IEvents
{
	[Property] public int MaximumExecutionLevel { get; set; }
	[Property] public int ExecutionKillGain { get; set; }
	[Property] public Color ExecutionBarColor { get; set; }
	[Sync( SyncFlags.FromHost )] public int ExecutionLevel { get; private set; }

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		var bounds = painter.Bounds;
		var width = bounds.Width / 8;
		var bar = new Rect( bounds.Center.x - width / 2, bounds.Top + bounds.Height * (8f / 9), width, bounds.Height / 40 );
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black.WithAlpha( ExecutionBarColor.a );
		painter.Rect( bar );
		if ( ExecutionLevel <= 0 || MaximumExecutionLevel <= 0 ) return;
		bar = bar.Shrink( 2 );
		bar.Width *= (float)ExecutionLevel / MaximumExecutionLevel;
		painter.Fill = ExecutionBarColor;
		painter.Rect( bar );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( death.DamageInfo.Weapon != GameObject ) return;
		if ( death.Victim.GetComponent<BaseNpc>() is null && death.Victim.GetComponent<PlayerController>() is null ) return;
		ExecutionLevel = System.Math.Min( MaximumExecutionLevel, ExecutionLevel + ExecutionKillGain );
	}
}
