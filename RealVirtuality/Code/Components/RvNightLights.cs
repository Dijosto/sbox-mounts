namespace RealVirtuality;

/// <summary>
/// Places a small pool of shadowless <see cref="PointLight"/>s on the nearest street lamps
/// and runway lights around the camera at dusk and night.
/// </summary>
public sealed class RvNightLights : Component, Component.ExecuteInEditor
{
	const int MaxActiveLights = 28;
	const float MaxRange = 180f * RvUtility.Inches;
	const float CellSize = WorldPlacements.CellMetres * RvUtility.Inches;
	const float UpdateInterval = 0.25f;

	[Property] public string ScenePath { get; set; }
	[Property] public RvEnvironment Environment { get; set; }
	[Property] public DirectionalLight Sun { get; set; }

	readonly List<PointLight> pool = [];
	readonly List<(WorldPlacements.WorldLamp Lamp, float DistSq)> candidates = [];

	WorldPlacements world;
	Vector3 lastCameraPos;
	TimeSince sinceUpdate;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( world is null )
		{
			if ( MountUtility.FindLoader( ScenePath ) is not WorldSceneLoader loader )
				return;

			world = loader.Placements;
		}

		if ( world.LampCells.Count == 0 )
			return;

		float nightFactor = ComputeNightFactor();
		if ( nightFactor <= 0.01f )
		{
			DisableAll();
			return;
		}

		if ( Scene.Camera is not { } camera )
			return;

		var camPos = camera.WorldPosition;
		if ( sinceUpdate < UpdateInterval && camPos.DistanceSquared( lastCameraPos ) < (15f * RvUtility.Inches) * (15f * RvUtility.Inches) )
			return;

		sinceUpdate = 0;
		lastCameraPos = camPos;

		var mapPos = camPos + world.Origin;
		int camEast = (int)MathF.Floor( -mapPos.y / CellSize );
		int camNorth = (int)MathF.Floor( mapPos.x / CellSize );
		float maxRangeSq = MaxRange * MaxRange;

		candidates.Clear();
		for ( int de = -2; de <= 2; de++ )
		{
			for ( int dn = -2; dn <= 2; dn++ )
			{
				if ( !world.LampCells.TryGetValue( (camEast + de, camNorth + dn), out var cellLamps ) )
					continue;

				foreach ( var lamp in cellLamps )
				{
					float distSq = lamp.Position.DistanceSquared( camPos );
					if ( distSq <= maxRangeSq )
						candidates.Add( (lamp, distSq) );
				}
			}
		}

		candidates.Sort( static ( a, b ) => a.DistSq.CompareTo( b.DistSq ) );

		int count = Math.Min( candidates.Count, MaxActiveLights );
		for ( int i = 0; i < count; i++ )
		{
			var (lamp, distSq) = candidates[i];
			var light = GetOrCreateLight( i );
			float dist = MathF.Sqrt( distSq );
			float distFade = 1f - Math.Clamp( (dist - MaxRange * 0.72f) / (MaxRange * 0.28f), 0f, 1f );

			light.GameObject.Enabled = true;
			light.WorldPosition = lamp.Position;
			light.Radius = lamp.Radius;
			light.Shadows = false;
			light.FogMode = Light.FogInfluence.Disabled;
			light.Attenuation = 1.0f;
			light.LightColor = lamp.Color * (nightFactor * distFade * 3.4f);
		}

		for ( int i = count; i < pool.Count; i++ )
			pool[i].GameObject.Enabled = false;
	}

	float ComputeNightFactor()
	{
		float elevDeg;
		if ( Environment.IsValid() )
		{
			elevDeg = Environment.SunElevation;
		}
		else if ( Sun.IsValid() )
		{
			float sinElev = Math.Clamp( -Sun.WorldRotation.Forward.z, -1f, 1f );
			elevDeg = MathF.Asin( sinElev ) * (180f / MathF.PI);
		}
		else
		{
			return 0f;
		}

		return 1f - Math.Clamp( (elevDeg + 1f) / 6f, 0f, 1f );
	}

	PointLight GetOrCreateLight( int index )
	{
		while ( pool.Count <= index )
		{
			var go = new GameObject( GameObject, false, $"NightLight {pool.Count}" );
			go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;

			var light = go.AddComponent<PointLight>();
			light.Shadows = false;
			light.FogMode = Light.FogInfluence.Disabled;
			light.Attenuation = 1.0f;
			pool.Add( light );
		}

		return pool[index];
	}

	void DisableAll()
	{
		foreach ( var light in pool )
		{
			if ( light.IsValid() && light.GameObject.IsValid() )
				light.GameObject.Enabled = false;
		}
	}

	protected override void OnDisabled() => ReleasePool();
	protected override void OnDestroy() => ReleasePool();

	void ReleasePool()
	{
		foreach ( var light in pool )
		{
			if ( light.IsValid() && light.GameObject.IsValid() )
				light.GameObject.Destroy();
		}
		pool.Clear();
	}
}
