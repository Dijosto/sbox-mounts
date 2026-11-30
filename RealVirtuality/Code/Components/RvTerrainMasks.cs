namespace RealVirtuality;

/// <summary>
/// Full-resolution terrain material masks near this view, with one archive read in flight.
/// </summary>
public sealed class RvTerrainMasks : Component
{
	[Property] public string MaterialPath { get; set; }
	Terrain terrain;
	Material original, material;
	TerrainMaskCache cache;
	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { } camera )
			return;
		if ( material is null )
		{
			var source = (MountUtility.FindLoader( MaterialPath ) as WorldMaterialLoader)?.MaskSource;
			if ( source is null )
				return;
			var ground = GetComponent<Terrain>();
			if ( ground?.Storage is null || ground.MaterialOverride is not { } overridden )
				return;
			terrain = ground;
			original = overridden;
			material = original.CreateCopy();
			cache = new TerrainMaskCache( source, material );
			terrain.MaterialOverride = material;
		}
		var local = WorldTransform.PointToLocal( camera.WorldPosition ) / RvUtility.Inches;
		float halfCell = terrain.Storage.TerrainSize / (2 * terrain.Storage.Resolution * RvUtility.Inches);
		cache.UpdateWindow( terrain.Storage.TerrainSize / RvUtility.Inches - local.y - halfCell, local.x - halfCell );
	}

	protected override void OnDisabled()
	{
		if ( terrain.IsValid() && terrain.MaterialOverride == material )
			terrain.MaterialOverride = original;
		cache?.Dispose();
		cache = null;
		original = material = null;
	}
}
