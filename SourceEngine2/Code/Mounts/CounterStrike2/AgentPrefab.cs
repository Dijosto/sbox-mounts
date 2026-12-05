using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;
using System.IO;
using System.Threading.Tasks;

namespace CounterStrike2;

sealed class AgentPrefab : ResourceLoader<CounterStrikeMount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var path = $"mount://{Host.Ident}/agents/models/ctm_sas/ctm_sas.vmdl";
		var loader = Host.GetByPath( path );
		if ( loader is null || await loader.GetOrCreate() is not Model { IsError: false } model )
			throw new InvalidDataException( $"Missing agent model {path}" );

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "SAS Agent" )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( false, "SAS Agent" ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "npc" );
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			var capsule = go.AddComponent<CapsuleCollider>();
			capsule.Radius = 16;
			capsule.Start = Vector3.Up * capsule.Radius;
			capsule.End = Vector3.Up * (model.Bounds.Size.z - capsule.Radius);
			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = capsule.Radius;
			agent.Height = model.Bounds.Size.z;
			go.AddComponent<NavigationLayer>().MovementMode = NavigationLayer.MovementModes.Kinematic;
			go.AddComponent<SensesLayer>();
			var animation = go.AddComponent<AnimationLayer>();
			var npc = go.AddComponent<CounterStrikeAgent>();
			npc.Animation = animation;
			npc.Renderer = renderer;
			npc.DisplayName = "SAS Agent";
			go.Enabled = true;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}
