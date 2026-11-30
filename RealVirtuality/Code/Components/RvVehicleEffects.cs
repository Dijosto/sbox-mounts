namespace RealVirtuality;

/// <summary>
/// Runtime vehicle polish for drivable RV cars: auto-enables headlights at night on engine start,
/// drives shadowless brake/reverse/tail PointLights, and spawns terrain-aware wheel dust puffs.
/// </summary>
public sealed class RvVehicleEffects : Component
{
	[Property] public Vector3 LeftTaillightPos { get; set; }
	[Property] public Vector3 RightTaillightPos { get; set; }
	[Property] public Vector3 LeftHeadlightPos { get; set; }
	[Property] public Vector3 RightHeadlightPos { get; set; }
	[Property] public Vector3 RearLeftWheelPos { get; set; }
	[Property] public Vector3 RearRightWheelPos { get; set; }

	Component vehicle;
	PropertyDescription propEngineOn;
	PropertyDescription propBrakeInput;
	PropertyDescription propWheelsLocked;
	PropertyDescription propReversing;
	PropertyDescription propSpeed;
	PropertyDescription propSkidSpeed;

	Component lightsComp;
	PropertyDescription propLightMode;

	SpotLight leftTail, rightTail;
	SpriteRenderer leftTailLens, rightTailLens, leftHeadLens, rightHeadLens;
	bool wasEngineOn;
	bool resolved;
	TimeSince sinceDust;

	static Sprite dustSprite;
	static Sprite DustSprite => dustSprite ??= Sprite.FromTexture( Texture.Load( "textures/particles/smoke/smoke_static_a.vtex" ) );

	void Resolve()
	{
		if ( resolved )
			return;

		resolved = true;
		if ( TypeLibrary.GetType( "FourWheelVehicle" ) is { } vType )
		{
			vehicle = Components.Get( vType.TargetType, FindMode.EverythingInSelf );
			propEngineOn = vType.GetProperty( "IsEngineOn" );
			propBrakeInput = vType.GetProperty( "BrakeInput" );
			propWheelsLocked = vType.GetProperty( "WheelsLocked" );
			propReversing = vType.GetProperty( "Reversing" );
			propSpeed = vType.GetProperty( "Speed" );
			propSkidSpeed = vType.GetProperty( "SkidSpeed" );
		}

		if ( TypeLibrary.GetType( "VehicleLights" ) is { } lType )
		{
			lightsComp = Components.Get( lType.TargetType, FindMode.EverythingInSelf );
			propLightMode = lType.GetProperty( "Mode" );
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;

		Resolve();
		if ( !vehicle.IsValid() )
			return;

		bool engineOn = propEngineOn?.GetValue( vehicle ) is true;
		if ( engineOn && !wasEngineOn )
			TryAutoHeadlights();
		wasEngineOn = engineOn;

		UpdateTaillights();
		UpdateWheelDust();
	}

	void TryAutoHeadlights()
	{
		if ( !lightsComp.IsValid() || propLightMode is null || !Networking.IsHost )
			return;

		var env = Scene.GetAllComponents<RvEnvironment>().FirstOrDefault();
		if ( env is null || env.SunElevation >= 2f )
			return;

		var current = propLightMode.GetValue( lightsComp );
		if ( current is not null && Convert.ToInt32( current ) == 0 && propLightMode.PropertyType.IsEnum )
			propLightMode.SetValue( lightsComp, Enum.ToObject( propLightMode.PropertyType, 1 ) );
	}

	void EnsureTaillights()
	{
		if ( leftTail.IsValid() && rightTail.IsValid() )
			return;

		SpotLight CreateTail( string name, Vector3 localPos )
		{
			var go = new GameObject( GameObject, false, name );
			go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			go.LocalPosition = localPos + new Vector3( -3f, 0f, 0f );
			// Aimed straight back and slightly down so nothing leaks into the cabin or onto the wheels.
			go.LocalRotation = Rotation.From( 14f, 180f, 0f );
			var light = go.AddComponent<SpotLight>();
			light.Shadows = false;
			light.FogMode = Light.FogInfluence.Disabled;
			light.ConeInner = 28f;
			light.ConeOuter = 60f;
			light.Radius = 110f;
			light.Attenuation = 1.6f;
			return light;
		}

		leftTail = CreateTail( "Taillight Left", LeftTaillightPos );
		rightTail = CreateTail( "Taillight Right", RightTaillightPos );
	}

	static Sprite glowSprite;
	static Sprite GlowSprite => glowSprite ??= Sprite.FromTexture( Texture.Load( "textures/particles/flares/light_glow_01.vtex" ) );

	SpriteRenderer CreateLens( string name, Vector3 localPos )
	{
		var go = new GameObject( GameObject, false, name );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.LocalPosition = localPos;
		var sprite = go.AddComponent<SpriteRenderer>();
		sprite.Sprite = GlowSprite;
		sprite.Additive = true;
		sprite.Shadows = false;
		return sprite;
	}

	void SetLens( ref SpriteRenderer lens, string name, Vector3 localPos, Color? color, Vector2 size )
	{
		if ( color is not { } c )
		{
			if ( lens.IsValid() ) lens.GameObject.Enabled = false;
			return;
		}

		if ( !lens.IsValid() )
			lens = CreateLens( name, localPos );

		lens.GameObject.Enabled = true;
		lens.GameObject.LocalPosition = localPos;
		lens.Color = c;
		lens.Size = size;
	}

	void UpdateTaillights()
	{
		bool engineOn = propEngineOn?.GetValue( vehicle ) is true;
		bool reversing = propReversing?.GetValue( vehicle ) is true;
		float brake = propBrakeInput?.GetValue( vehicle ) is float b ? b : 0f;
		bool locked = propWheelsLocked?.GetValue( vehicle ) is true;
		bool headlightsOn = lightsComp.IsValid() && propLightMode?.GetValue( lightsComp ) is { } mode && Convert.ToInt32( mode ) != 0;
		bool braking = engineOn && (brake > 0.05f || locked);
		reversing &= engineOn;

		Color? color = null;
		Color? lensColor = null;
		Vector2 lensSize = new( 8f, 6f );
		if ( reversing )
		{
			color = new Color( 1.0f, 0.96f, 0.88f ) * 0.95f;
			lensColor = new Color( 1.0f, 0.96f, 0.88f, 0.9f );
			lensSize = new( 10f, 8f );
		}
		else if ( braking )
		{
			color = new Color( 1.0f, 0.05f, 0.02f ) * 0.75f;
			lensColor = new Color( 1.0f, 0.06f, 0.03f, 0.95f );
			lensSize = new( 11f, 9f );
		}
		else if ( headlightsOn )
		{
			color = new Color( 0.9f, 0.04f, 0.02f ) * 0.35f;
			lensColor = new Color( 0.85f, 0.04f, 0.02f, 0.65f );
		}

		if ( color is not { } activeColor )
		{
			if ( leftTail.IsValid() ) leftTail.GameObject.Enabled = false;
			if ( rightTail.IsValid() ) rightTail.GameObject.Enabled = false;
		}
		else
		{
			EnsureTaillights();
			leftTail.GameObject.Enabled = true;
			rightTail.GameObject.Enabled = true;
			leftTail.LightColor = activeColor;
			rightTail.LightColor = activeColor;
		}

		SetLens( ref leftTailLens, "Taillight Lens Left", LeftTaillightPos + new Vector3( -0.5f, 0f, 0f ), lensColor, lensSize );
		SetLens( ref rightTailLens, "Taillight Lens Right", RightTaillightPos + new Vector3( -0.5f, 0f, 0f ), lensColor, lensSize );

		Color? headColor = headlightsOn ? new Color( 1.0f, 0.94f, 0.80f, 0.9f ) : (Color?)null;
		SetLens( ref leftHeadLens, "Headlight Lens Left", LeftHeadlightPos + new Vector3( 0.5f, 0f, 0f ), headColor, new Vector2( 12f, 12f ) );
		SetLens( ref rightHeadLens, "Headlight Lens Right", RightHeadlightPos + new Vector3( 0.5f, 0f, 0f ), headColor, new Vector2( 12f, 12f ) );
	}

	void UpdateWheelDust()
	{
		if ( sinceDust < 0.11f )
			return;

		float speed = propSpeed?.GetValue( vehicle ) is float s ? MathF.Abs( s ) : 0f;
		float skid = propSkidSpeed?.GetValue( vehicle ) is float sk ? sk : 0f;
		if ( speed < 120f && skid < 40f )
			return;

		sinceDust = 0;
		float intensity = Math.Clamp( MathF.Max( (speed - 120f) / 650f, skid / 250f ), 0.15f, 1f );
		EmitWheelDust( RearLeftWheelPos, intensity, skid > 60f );
		EmitWheelDust( RearRightWheelPos, intensity, skid > 60f );
	}

	void EmitWheelDust( Vector3 localWheelPos, float intensity, bool skidding )
	{
		var wheelWorld = WorldTransform.PointToWorld( localWheelPos );
		var tr = Scene.Trace.Ray( wheelWorld + Vector3.Up * 12f, wheelWorld - Vector3.Up * 36f )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();

		if ( !tr.Hit )
			return;

		string surf = tr.Surface?.ResourceName ?? "";
		bool paved = surf.Contains( "asphalt", StringComparison.OrdinalIgnoreCase )
			|| surf.Contains( "concrete", StringComparison.OrdinalIgnoreCase )
			|| surf.Contains( "metal", StringComparison.OrdinalIgnoreCase );

		if ( paved && !skidding )
			return;

		var cloud = Scene.CreateObject( false );
		cloud.Name = "Wheel dust";
		cloud.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		cloud.WorldPosition = tr.HitPosition + Vector3.Up * 4f;

		var effect = cloud.AddComponent<ParticleEffect>();
		effect.Lifetime = new ParticleFloat( 0.8f, 1.4f );
		effect.Force = true;
		effect.ForceDirection = Vector3.Up * 18f;
		effect.Damping = 1.6f;

		var renderer = cloud.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = DustSprite;
		renderer.Lighting = true;
		renderer.DepthFeather = 10f;

		cloud.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 1.6f;
		cloud.Enabled = true;

		var p = effect.Emit( tr.HitPosition + Vector3.Up * 4f, 0f );
		p.Velocity = WorldTransform.Backward * (35f * intensity) + Vector3.Up * (22f * intensity) + Vector3.Random.WithZ( 0 ) * 18f;
		p.StartScale = MathX.Lerp( 14f, 34f, intensity );
		p.Size = p.StartScale;
		p.Color = paved ? new Color( 0.78f, 0.78f, 0.78f ) : new Color( 0.62f, 0.54f, 0.42f );
		p.Alpha = MathX.Lerp( 0.14f, 0.34f, intensity );
	}

	protected override void OnDisabled() => Cleanup();
	protected override void OnDestroy() => Cleanup();

	void Cleanup()
	{
		if ( leftTail.IsValid() && leftTail.GameObject.IsValid() ) leftTail.GameObject.Destroy();
		if ( rightTail.IsValid() && rightTail.GameObject.IsValid() ) rightTail.GameObject.Destroy();
		foreach ( var lens in new[] { leftTailLens, rightTailLens, leftHeadLens, rightHeadLens } )
		{
			if ( lens.IsValid() && lens.GameObject.IsValid() ) lens.GameObject.Destroy();
		}
		leftTailLens = rightTailLens = leftHeadLens = rightHeadLens = null;
		leftTail = null;
		rightTail = null;
	}
}
