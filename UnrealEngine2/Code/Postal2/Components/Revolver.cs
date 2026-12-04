using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Revolver : Firearm, Component.IDamageable.IEvents
{
	[Property] public int MaximumExecutionLevel { get; set; }
	[Property] public int ExecutionKillGain { get; set; }
	[Sync( SyncFlags.FromHost )] public int ExecutionLevel { get; private set; }

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( death.DamageInfo.Weapon != GameObject ) return;
		if ( death.Victim.GetComponent<BaseNpc>() is null && death.Victim.GetComponent<PlayerController>() is null ) return;
		ExecutionLevel = System.Math.Min( MaximumExecutionLevel, ExecutionLevel + ExecutionKillGain );
	}
}
