using Sandbox.Rendering;

namespace RealVirtuality;

/// <summary>
/// Renders Real Virtuality's sun corona and optical lens flare ghosts using each title's own
/// authored textures (slunce_ca.paa and flare1..6_ca.paa), branching style for Arma 2, Arma 3, and DayZ.
/// </summary>
public sealed class RvLensFlare : Component, Component.ExecuteInEditor
{
	[Property] public string MountIdent { get; set; }
	[Property] public string HaloTexturePath { get; set; }
	[Property] public string[] GhostTexturePaths { get; set; } = [];
	[Property] public RvEnvironment Environment { get; set; }
	[Property] public DirectionalLight Sun { get; set; }

	readonly record struct GhostSpec( int TextureIndex, float AxisPos, float SizeRatio, float Brightness, Color Tint );

	// Arma 2: warm golden-amber corona + distinct classic ringed/hexagonal optical ghosts.
	static readonly GhostSpec[] Arma2Ghosts =
	[
		new( 0,  0.35f, 0.14f, 0.45f, new Color( 1.00f, 0.86f, 0.62f ) ),
		new( 1,  0.62f, 0.09f, 0.38f, new Color( 0.88f, 0.96f, 1.00f ) ),
		new( 2,  0.90f, 0.18f, 0.30f, new Color( 1.00f, 0.78f, 0.50f ) ),
		new( 3,  1.25f, 0.11f, 0.34f, new Color( 0.76f, 0.92f, 1.00f ) ),
		new( 4,  1.58f, 0.24f, 0.28f, new Color( 1.00f, 0.82f, 0.58f ) ),
		new( 5,  1.95f, 0.32f, 0.22f, new Color( 0.95f, 0.72f, 0.48f ) )
	];

	// Arma 3: crisp high-HDR Mediterranean solar starburst + subtle chromatic ghosts.
	static readonly GhostSpec[] Arma3Ghosts =
	[
		new( 0,  0.28f, 0.16f, 0.36f, new Color( 1.00f, 0.94f, 0.82f ) ),
		new( 1,  0.55f, 0.08f, 0.32f, new Color( 0.78f, 0.90f, 1.00f ) ),
		new( 2,  0.82f, 0.12f, 0.26f, new Color( 1.00f, 0.84f, 0.68f ) ),
		new( 3,  1.18f, 0.20f, 0.24f, new Color( 0.85f, 0.95f, 1.00f ) ),
		new( 4,  1.52f, 0.10f, 0.22f, new Color( 1.00f, 0.76f, 0.58f ) ),
		new( 5,  1.88f, 0.28f, 0.18f, new Color( 0.90f, 0.82f, 1.00f ) )
	];

	// DayZ: restrained, softer cool-tinted corona + subtle ghosts that fade quickly under haze.
	static readonly GhostSpec[] DayZGhosts =
	[
		new( 0,  0.40f, 0.12f, 0.24f, new Color( 0.95f, 0.96f, 0.98f ) ),
		new( 1,  0.75f, 0.08f, 0.20f, new Color( 0.84f, 0.92f, 0.98f ) ),
		new( 3,  1.20f, 0.16f, 0.18f, new Color( 0.96f, 0.88f, 0.78f ) ),
		new( 4,  1.65f, 0.22f, 0.14f, new Color( 0.88f, 0.92f, 0.96f ) )
	];

	CommandList commandList;
	CameraComponent attachedCamera;
	Material haloMaterial;
	Material[] ghostMaterials = [];
	bool loaded;
	float visibility;

	protected override void OnDisabled()
	{
		DetachCommandList();
		visibility = 0f;
	}

	protected override void OnDestroy()
	{
		DetachCommandList();
		haloMaterial = null;
		ghostMaterials = [];
		loaded = false;
	}

	void DetachCommandList()
	{
		if ( attachedCamera.IsValid() && commandList is not null )
			attachedCamera.RemoveCommandList( commandList );

		attachedCamera = null;
	}

	void EnsureLoaded()
	{
		if ( loaded )
			return;
		loaded = true;

		haloMaterial = CreateFlareMaterial( HaloTexturePath, proceduralMode: 1f );
		if ( GhostTexturePaths is { Length: > 0 } )
		{
			ghostMaterials = new Material[GhostTexturePaths.Length];
			for ( int i = 0; i < GhostTexturePaths.Length; i++ )
				ghostMaterials[i] = CreateFlareMaterial( GhostTexturePaths[i], proceduralMode: 2f );
		}
		else
		{
			ghostMaterials = [CreateProceduralFlare( "rv_flare_ghost_fallback", 2f )];
		}
	}

	static Material CreateFlareMaterial( string texturePath, float proceduralMode )
	{
		if ( !string.IsNullOrWhiteSpace( texturePath ) )
		{
			var tex = Texture.Load( texturePath );
			if ( tex.IsValid() && !tex.IsError )
			{
				var mat = Material.Create( $"rv_flare_{texturePath}", "shaders/rv_flare.shader" );
				mat.Set( "g_tColor", tex );
				mat.Set( "g_flProcedural", 0f );
				return mat;
			}
		}

		return CreateProceduralFlare( $"rv_flare_proc_{proceduralMode}", proceduralMode );
	}

	static Material CreateProceduralFlare( string name, float mode )
	{
		var mat = Material.Create( name, "shaders/rv_flare.shader" );
		mat.Set( "g_flProcedural", mode );
		return mat;
	}

	protected override void OnPreRender()
	{
		if ( Application.IsDedicatedServer )
			return;

		var camera = Scene?.Camera;
		if ( !camera.IsValid() )
		{
			DetachCommandList();
			visibility = 0f;
			return;
		}

		EnsureLoaded();

		if ( attachedCamera != camera )
		{
			DetachCommandList();
			commandList ??= new CommandList( "RV Lens Flare" );
			camera.AddCommandList( commandList, Stage.BeforePostProcess, 100 );
			attachedCamera = camera;
		}

		commandList.Reset();

		if ( !Sun.IsValid() || Sun.Intensity <= 0.05f )
		{
			visibility = 0f;
			return;
		}

		// Use the actual sun direction from RvEnvironment (at night Sun's DirectionalLight is reused for moonlight).
		if ( Environment.IsValid() && Environment.SunElevation <= -0.5f )
		{
			visibility = 0f;
			return;
		}

		var sunDir = Environment.IsValid() ? Environment.SunDirection : (-Sun.WorldRotation.Forward).Normal;
		if ( sunDir.z < -0.02f )
		{
			visibility = 0f;
			return;
		}

		// Only visible when the sun is in front of the camera.
		float viewDot = Vector3.Dot( camera.WorldRotation.Forward, sunDir );
		if ( viewDot <= 0.15f )
		{
			visibility = 0f;
			return;
		}

		// The direction-aware projection preserves off-screen coordinates.
		var uv = camera.PointToScreenNormal( camera.WorldPosition + sunDir * 50000f, out var behind );
		var viewport = camera.ScreenRect;
		var screenSize = viewport.Size;
		if ( behind || !(uv.x > 0f && uv.x < 1f && uv.y > 0f && uv.y < 1f) || screenSize.x <= 1f || screenSize.y <= 1f )
		{
			visibility = 0f;
			return;
		}

		var local = uv * screenSize;
		var screenPos = viewport.Position + local;
		float minDim = MathF.Min( screenSize.x, screenSize.y );
		float edgeDistance = MathF.Min( MathF.Min( local.x, screenSize.x - local.x ), MathF.Min( local.y, screenSize.y - local.y ) );
		float edgeFade = Math.Clamp( edgeDistance / (minDim * 0.05f), 0f, 1f );

		// 5-ray occlusion probe against terrain, buildings, and solid props.
		float targetVis = SampleOcclusion( camera.WorldPosition, sunDir );
		float horizonFade = Math.Clamp( (sunDir.z + 0.01f) / 0.08f, 0f, 1f );
		float overcast = Environment.IsValid() ? Environment.CurrentOvercast : 0.2f;
		float fog = Environment.IsValid() ? Environment.CurrentFog : 0f;
		float weatherFade = Math.Clamp( (1f - overcast * 0.85f) * (1f - fog * 0.75f), 0f, 1f );
		targetVis *= horizonFade * weatherFade;

		float dt = MathF.Max( Time.Delta, 0.001f );
		visibility = MathX.Lerp( visibility, targetVis, Math.Clamp( dt * 14f, 0f, 1f ) );
		if ( visibility <= 0.002f )
			return;

		// Branch flare profile by mounted game (Arma 2 vs Arma 3 vs DayZ).
		bool isArma3 = string.Equals( MountIdent, "arma3", StringComparison.OrdinalIgnoreCase );
		bool isDayZ = string.Equals( MountIdent, "dayz", StringComparison.OrdinalIgnoreCase );
		var ghosts = isArma3 ? Arma3Ghosts : isDayZ ? DayZGhosts : Arma2Ghosts;

		float sunPower = Math.Clamp( Sun.Intensity * 0.5f, 0.2f, 2.2f ) * visibility * edgeFade;
		float lowSun = 1f - Math.Clamp( sunDir.z / 0.25f, 0f, 1f );
		var sunColor = Color.Lerp( Sun.LightColor, new Color( 1.0f, 0.68f, 0.34f ), lowSun * 0.65f );

		// 1. Sun corona / halo centered on the sun (slunce_ca.paa).
		if ( haloMaterial.IsValid() )
		{
			float haloScale = isArma3 ? 0.42f : isDayZ ? 0.32f : 0.38f;
			float haloSize = minDim * haloScale * (0.85f + 0.25f * MathF.Pow( Math.Clamp( viewDot, 0f, 1f ), 4f ));
			float haloBright = (isArma3 ? 1.45f : isDayZ ? 0.90f : 1.25f) * sunPower;
			DrawCenteredQuad( screenPos, haloSize, haloMaterial, sunColor.WithAlpha( Math.Clamp( haloBright, 0f, 2.5f ) ) );
		}

		// 2. Optical ghosts along the line from the sun through the screen center.
		var center = viewport.Center;
		var axis = center - screenPos;
		float angleFade = MathF.Pow( Math.Clamp( (viewDot - 0.35f) / 0.65f, 0f, 1f ), 1.4f );
		if ( angleFade <= 0.002f || ghostMaterials.Length == 0 )
			return;

		foreach ( var ghost in ghosts )
		{
			var mat = ghostMaterials[ghost.TextureIndex % ghostMaterials.Length];
			if ( !mat.IsValid() )
				continue;

			var pos = sunPosToGhost( screenPos, axis, ghost.AxisPos );
			float size = minDim * ghost.SizeRatio;
			var color = (sunColor * ghost.Tint).WithAlpha( Math.Clamp( ghost.Brightness * sunPower * angleFade, 0f, 1.5f ) );
			DrawCenteredQuad( pos, size, mat, color );
		}
	}

	static Vector2 sunPosToGhost( Vector2 sunPos, Vector2 axis, float t ) => sunPos + axis * t;

	void DrawCenteredQuad( Vector2 center, float size, Material material, Color color )
	{
		float half = size * 0.5f;
		commandList.DrawQuad( new Rect( center.x - half, center.y - half, size, size ), material, color );
	}

	float SampleOcclusion( Vector3 origin, Vector3 sunDir )
	{
		const float TraceDistance = 120000f;
		var right = Vector3.Cross( sunDir, Vector3.Up );
		if ( right.LengthSquared < 0.001f )
			right = Vector3.Right;
		else
			right = right.Normal;
		var up = Vector3.Cross( right, sunDir ).Normal;

		// Angular radius of the sun disc (~0.5 deg ≈ 0.009 rad) for soft partial occlusion behind silhouettes.
		const float Spread = 0.009f;
		int unoccluded = 0;

		if ( !RayBlocked( origin, sunDir, TraceDistance ) ) unoccluded++;
		if ( !RayBlocked( origin, (sunDir + right * Spread).Normal, TraceDistance ) ) unoccluded++;
		if ( !RayBlocked( origin, (sunDir - right * Spread).Normal, TraceDistance ) ) unoccluded++;
		if ( !RayBlocked( origin, (sunDir + up * Spread).Normal, TraceDistance ) ) unoccluded++;
		if ( !RayBlocked( origin, (sunDir - up * Spread).Normal, TraceDistance ) ) unoccluded++;

		return unoccluded / 5f;
	}

	bool RayBlocked( Vector3 origin, Vector3 dir, float distance )
	{
		var tr = Scene.Trace.Ray( origin + dir * 24f, origin + dir * distance )
			.WithoutTags( "player", "water", "trigger" )
			.Run();
		return tr.Hit;
	}
}
