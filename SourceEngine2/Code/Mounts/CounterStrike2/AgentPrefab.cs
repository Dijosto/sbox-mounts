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
			var visual = new GameObject( go, false, "Agent model" ) { LocalTransform = Transform.Zero };
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			visual.Enabled = true;
			var hull = go.AddComponent<BoxCollider>();
			hull.Scale = new Vector3( 32, 32, 72 );
			hull.Center = Vector3.Up * 36;
			// Navigation controls ground acceleration and braking.
			hull.Friction = 0;
			var body = go.AddComponent<Rigidbody>();
			body.Locking = new PhysicsLock { Pitch = true, Roll = true, Yaw = true };
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = hull.Scale.x / 2;
			agent.Height = hull.Scale.z;
			go.AddComponent<NavigationLayer>();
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
