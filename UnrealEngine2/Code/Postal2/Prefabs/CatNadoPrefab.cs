using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class CatNadoPrefab( string model, string fallGraph, string spinModel, string spinGraph, string[] skins, float radius, float height, float speed, float duration,
	float acceleration, float groundSpeed, float endRadius, float damage, float attachTime, string dust, string mist, string moveSound, string attackSound, float soundRadius,
	string deathEffect, string deathSound, string endSound )
	: Base.WorldModelPrefab( model, null, skinned: true )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		var path = $"mount://{Host.Ident}";
		root.NetworkMode = NetworkMode.Object;
		var visual = (SkinnedModelRenderer)renderer;
		visual.UseAnimGraph = true;
		visual.Animation.Graph = Graph.Load( $"{path}/{fallGraph}" );
		var collider = root.AddComponent<BoxCollider>();
		collider.Scale = new Vector3( radius, radius, height ) * (2 * Units.InchesPerUnit);
		var body = root.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		body.LinearDamping = 0;
		body.Locking = new() { Pitch = true, Roll = true };
		var cat = root.AddComponent<DervishCat>();
		cat.Visual = visual;
		cat.MoveEffects = Effects( dust, moveSound );
		cat.AttackEffects = Effects( mist, attackSound );
		cat.DeathEffect = GameObject.GetPrefab( $"{path}/{deathEffect}" );
		cat.DeathSound = GameResource.Load<SoundEvent>( $"{path}/{deathSound}" );
		cat.EndSound = GameResource.Load<SoundEvent>( $"{path}/{endSound}" );
		cat.Speed = speed * Units.InchesPerUnit;
		cat.MaxDuration = duration;
		cat.Acceleration = acceleration * Units.InchesPerUnit;
		cat.GroundSpeed = groundSpeed * Units.InchesPerUnit;
		cat.Damage = damage;
		cat.AttachTimeout = attachTime;
		cat.EndRadius = endRadius * Units.InchesPerUnit;
		cat.SpinModel = Model.Load( $"{path}/{spinModel}" );
		cat.SpinGraph = Graph.Load( $"{path}/{spinGraph}" );
		cat.Skins = skins.Select( skin => Material.Load( $"{path}/{skin}" ) ).ToArray();

		GameObject Effects( string effect, string sound )
		{
			var layer = GameObject.GetPrefab( $"{path}/{effect}" ).Clone( new CloneConfig { Parent = root, StartEnabled = false, Transform = Transform.Zero } );
			layer.NetworkMode = NetworkMode.Snapshot;
			var loop = layer.AddComponent<SoundPointComponent>();
			loop.SoundEvent = GameResource.Load<SoundEvent>( $"{path}/{sound}" );
			loop.DistanceAttenuationOverride = true;
			loop.DistanceAttenuation = true;
			loop.Distance = soundRadius * Units.InchesPerUnit;
			return layer;
		}
	}
}
