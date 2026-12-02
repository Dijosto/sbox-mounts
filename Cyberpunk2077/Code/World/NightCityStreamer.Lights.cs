namespace Cyberpunk2077;

/// <summary>
/// Lights follow the game's own distances: one is lit while the camera is within its hide distance, and casts shadows
/// only within its shadow distance. There are tens of thousands across the city, and each shadow caster in view is
/// another render of everything around it, so lighting them all regardless would cost far more than the city itself.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// The share of its hide distance a light fades out over, from the far end, so it doesn't pop in and out.
	/// </summary>
	const float LightFadeShare = 0.2f;

	/// <summary>
	/// Shadows that are on stay on this much further out, so a light at the edge of its range doesn't flicker.
	/// </summary>
	const float ShadowMargin = 1.1f;

	/// <summary>
	/// A sector's light. Its object is only created once the camera first comes within range, and switched off again
	/// beyond it.
	/// </summary>
	sealed class StreamedLight
	{
		public readonly LightPlacement Placement;
		public readonly float HideDistance;
		public readonly float ShadowDistance;

		public Light Light;

		/// <summary>
		/// The light's brightness before fading.
		/// </summary>
		public float Intensity;

		public StreamedLight( LightPlacement placement )
		{
			Placement = placement;
			HideDistance = WorldLights.HideDistance( placement.Light );
			ShadowDistance = WorldLights.ShadowDistance( placement.Light );
		}
	}

	void AddLights( StreamedSector sector, List<LightPlacement> placements )
	{
		if ( placements.Count == 0 ) return;

		sector.Lights = new StreamedLight[placements.Count];
		sector.LightBounds = BBox.FromPositionAndSize( placements[0].Transform.Position );
		sector.LightReach = 0;

		for ( var i = 0; i < placements.Count; i++ )
		{
			var light = sector.Lights[i] = new StreamedLight( placements[i] );
			sector.LightBounds = sector.LightBounds.AddPoint( placements[i].Transform.Position );
			sector.LightReach = MathF.Max( sector.LightReach, light.HideDistance );
		}
	}

	/// <summary>
	/// Light what the camera has come near, and put out what it has left.
	/// </summary>
	void UpdateLights()
	{
		foreach ( var sector in _sectors.Values )
		{
			if ( sector.Lights.Length == 0 ) continue;

			var inReach = sector.LightBounds.ClosestPoint( _camera ).Distance( _camera ) < sector.LightReach;
			if ( !inReach && sector.LightsLit == 0 ) continue;

			foreach ( var light in sector.Lights )
				Update( sector, light );
		}
	}

	void Update( StreamedSector sector, StreamedLight light )
	{
		var distance = light.Placement.Transform.Position.Distance( _camera );
		var isLit = light.Light is { GameObject.Enabled: true };

		if ( distance >= light.HideDistance )
		{
			if ( !isLit ) return;

			light.Light.GameObject.Enabled = false;
			sector.LightsLit--;
			return;
		}

		if ( light.Light is null )
		{
			light.Light = WorldLights.Create( sector.Root, light.Placement );
			light.Intensity = light.Light.Intensity;
		}

		if ( !isLit )
		{
			light.Light.GameObject.Enabled = true;
			sector.LightsLit++;
		}

		var fade = Math.Clamp( (light.HideDistance - distance) / (light.HideDistance * LightFadeShare), 0, 1 );
		light.Light.Intensity = light.Intensity * fade;
		light.Light.Shadows = distance < light.ShadowDistance * (light.Light.Shadows ? ShadowMargin : 1);
	}
}
