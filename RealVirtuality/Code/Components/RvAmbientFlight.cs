using Sandbox.Animation;

namespace RealVirtuality;

public class RvAmbientFlight : Component
{
	public enum Activity { Any, Day, Night }
	[Property] public Activity ActivePeriod { get; set; }
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public string Species { get; set; }
	[Property] public string CallSound { get; set; }
	[Property] public string FlightSound { get; set; }
	[Property] public string FlightClip { get; set; }
	[Property] public bool FliesOverSea { get; set; }
	[Property] public string ModelPath { get; set; }
	[Property] public string PopulationRule { get; set; }
	[Property] public float SpawnInterval { get; set; } = 8;
	[Property] public float Radius { get; set; }
	[Property] public float Height { get; set; }
	[Property] public float Probability { get; set; }
	[Property] public float MeadowProbability { get; set; } = -1;
	[Property] public float ForestProbability { get; set; } = -1;
	[Property] public Vector3? NearBodyProbability { get; set; }
	[Property] public bool WaterOnly { get; set; }
	[Property] public float Speed { get; set; } = 12 * RvUtility.Inches;
	GameObject bird;
	Vector3 center;
	float angle;
	TimeUntil nextAttempt;
	TimeUntil nextCall;
	TimeUntil habitatCheck;
	SoundEvent wingSound;
	SoundHandle wingPlayback;
	Terrain terrain;
	RvEnvironment environment;

	/// <summary>
	/// The sun's forward vector points along its rays. Upward rays place it below the horizon.
	/// When RvEnvironment is active it reuses Sun for moonlight at night, so read SunElevation directly.
	/// </summary>
	bool IsNight => environment.IsValid()
		? environment.SunElevation < 0f
		: Sun.IsValid() && Sun.WorldRotation.Forward.z > 0;

	static bool IsBody( GameObject candidate )
	{
		if ( candidate.Tags.Has( "ragdoll" ) || candidate.Root.Tags.Has( "ragdoll" ) )
			return true;
		var model = candidate.GetComponentInParent<ModelPhysics>()?.Model;
		return model.IsValid() && model.Bones.HasBone( "pelvis" ) && model.Bones.HasBone( "head" );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { } camera || Radius <= 0 )
			return;
		if ( !terrain.IsValid() )
			terrain = GetComponent<Terrain>();
		if ( !environment.IsValid() )
			environment = Scene.GetAllComponents<RvEnvironment>().FirstOrDefault();
		if ( terrain?.Storage is null )
			return;
		if ( ActivePeriod != Activity.Any )
		{

			if ( IsNight != (ActivePeriod == Activity.Night) )
			{
				if ( bird.IsValid() )
					Clear();
				return;
			}
		}
		var eye = camera.WorldPosition;
		if ( bird.IsValid() && (eye - bird.WorldPosition).WithZ( 0 ).Length > Radius )
			Clear();
		if ( !bird.IsValid() )
		{
			if ( nextAttempt > 0 )
				return;
			nextAttempt = SpawnInterval;
			var weights = new Vector3( Probability, MeadowProbability, ForestProbability );
			if ( !string.IsNullOrEmpty( PopulationRule ) )
			{
				center = eye;
				angle = Random.Shared.Float( 0, MathF.Tau );
				var site = center + new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 ) * (Radius * 0.55f);
				if ( !RvUtility.TryGroundHeight( terrain, site, out var z ) )
					return;
				weights = HabitatProbability.Evaluate( PopulationRule, waterDepth: Math.Max( 0, -z / RvUtility.Inches ),
					night: IsNight );
			}
			if ( NearBodyProbability is { } nearBody )
			{
				foreach ( var candidate in Scene.FindInPhysics( new Sphere( eye, Radius ) ) )
				{
					if ( !IsBody( candidate ) )
						continue;
					weights = nearBody;
					break;
				}
			}
			float chance = weights.x;
			if ( weights.y >= 0 && (weights.y != chance || weights.z != chance) )
			{
				var local = terrain.WorldTransform.PointToLocal( eye );
				if ( local.x < 0 || local.y < 0 || local.x >= terrain.Storage.TerrainSize || local.y >= terrain.Storage.TerrainSize )
					return;
				var surfacePath = terrain.GetMaterialAtWorldPosition( eye )?.BaseMaterial?.Surface?.ResourcePath;
				if ( surfacePath?.EndsWith( "rv_forest.surface" ) == true )
					chance = weights.z;
				else if ( surfacePath?.EndsWith( "grass.surface" ) == true )
					chance = weights.y;
			}
			if ( Random.Shared.Float( 0, 1 ) >= chance )
				return;
			var model = Model.Load( ModelPath );
			if ( !model.IsValid() || model.IsError )
				return;
			wingSound = string.IsNullOrEmpty( FlightSound ) ? null : GameResource.Load<SoundEvent>( FlightSound );
			if ( string.IsNullOrEmpty( PopulationRule ) )
			{
				center = eye;
				angle = Random.Shared.Float( 0, MathF.Tau );
			}
			bird = new GameObject( GameObject, false, Species );
			bird.Flags |= GameObjectFlags.NotNetworked;
			if ( !string.IsNullOrEmpty( FlightClip ) && Clip.Load( FlightClip ) is { IsBound: true } clip )
			{
				var renderer = bird.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = true;
				var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
				renderer.Animation.Graph = graph.Create( graph.Clip( clip, new() { Looping = true } ) );
			}
			else
				bird.AddComponent<ModelRenderer>().Model = model;
		}
		float orbit = Radius * 0.55f;
		angle += Time.Delta * (Speed / orbit);
		var radial = new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 );
		var position = center + radial * orbit;
		if ( !RvUtility.TryGroundHeight( terrain, position, out float surface ) )
		{
			Clear();
			return;
		}
		if ( (surface < 0 && !FliesOverSea) || (surface >= 0 && WaterOnly) )
		{
			Clear();
			return;
		}
		if ( !string.IsNullOrEmpty( PopulationRule ) && habitatCheck <= 0 )
		{
			habitatCheck = SpawnInterval;
			if ( HabitatProbability.Evaluate( PopulationRule, waterDepth: Math.Max( 0, -surface / RvUtility.Inches ),
				night: IsNight ).x <= 0 )
			{
				Clear();
				return;
			}
		}
		bird.WorldPosition = position.WithZ( Math.Max( 0, surface ) + Height );
		bird.WorldRotation = Rotation.LookAt( new Vector3( -radial.y, radial.x, 0 ) );
		bird.Enabled = true;
		if ( wingSound is not null && eye.Distance( bird.WorldPosition ) <= wingSound.Distance && wingPlayback?.IsPlaying != true )
			wingPlayback = bird.PlaySound( wingSound );
		if ( nextCall <= 0 && !string.IsNullOrEmpty( CallSound ) )
		{
			nextCall = Random.Shared.Float( 8, 24 );
			if ( GameResource.Load<SoundEvent>( CallSound ) is { } sound )
				bird.PlaySound( sound );
		}
	}

	void Clear()
	{
		wingPlayback?.Stop();
		wingPlayback = null;
		if ( bird.IsValid() )
			bird.Destroy();
		bird = null;
	}

	protected override void OnDisabled() => Clear();
}
