namespace RealVirtuality;

/// <summary>
/// Continuous RPM-driven engine audio for DayZ vehicles. Reads <c>FourWheelVehicle</c>'s synced
/// <c>IsEngineOn</c>, <c>SoundRpm</c>, and <c>ThrottleDown</c> and smoothly crossfades and pitch-modulates
/// DayZ's authentic RPM0–RPM5 and offload loops, matching DayZ's real revving and gear-shift feel.
/// </summary>
public sealed class RvEngineAudio : Component
{
	[Property] public string StartSound { get; set; }
	[Property] public string StopSound { get; set; }
	[Property] public string IdleSound { get; set; }
	[Property] public string Rpm1Sound { get; set; }
	[Property] public string Rpm2Sound { get; set; }
	[Property] public string Rpm3Sound { get; set; }
	[Property] public string Rpm4Sound { get; set; }
	[Property] public string Rpm5Sound { get; set; }
	[Property] public string OffloadSound { get; set; }
	[Property] public float MaxRpm { get; set; } = 4200f;

	// Band centers (normalized RPM 0..1) for smooth multi-layer crossfading.
	static readonly float[] BandCenters = [0.0f, 0.20f, 0.40f, 0.60f, 0.80f, 1.0f];

	Component vehicle;
	PropertyDescription propIsEngineOn;
	PropertyDescription propSoundRpm;
	PropertyDescription propThrottleDown;
	PropertyDescription propGear;

	readonly SoundEvent[] bandEvents = new SoundEvent[6];
	readonly SoundHandle[] bandHandles = new SoundHandle[6];
	SoundEvent startEvent, stopEvent, offloadEvent;
	SoundHandle offloadHandle;

	bool wasEngineOn;
	int lastGear;
	float shiftDip;
	float smoothRpm;
	float smoothLoad;
	bool resolved;

	void ResolveVehicle()
	{
		if ( resolved )
			return;

		resolved = true;
		var type = TypeLibrary.GetType( "FourWheelVehicle" );
		if ( type is null )
			return;

		vehicle = Components.Get( type.TargetType, FindMode.EverythingInSelf );
		propIsEngineOn = type.GetProperty( "IsEngineOn" );
		propSoundRpm = type.GetProperty( "SoundRpm" );
		propThrottleDown = type.GetProperty( "ThrottleDown" );
		propGear = type.GetProperty( "Gear" );

		static SoundEvent Load( string p ) => string.IsNullOrEmpty( p ) ? null : GameResource.Load<SoundEvent>( p );
		startEvent = Load( StartSound );
		stopEvent = Load( StopSound );
		offloadEvent = Load( OffloadSound );

		string[] paths = [IdleSound, Rpm1Sound, Rpm2Sound, Rpm3Sound, Rpm4Sound, Rpm5Sound];
		SoundEvent fallback = null;
		for ( int i = 0; i < paths.Length; i++ )
		{
			bandEvents[i] = Load( paths[i] ) ?? fallback;
			if ( bandEvents[i] is not null )
				fallback = bandEvents[i];
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;

		ResolveVehicle();
		if ( !vehicle.IsValid() || propIsEngineOn is null || propSoundRpm is null )
			return;

		bool engineOn = propIsEngineOn.GetValue( vehicle ) is true;
		float rawRpm = propSoundRpm.GetValue( vehicle ) is float r ? r : 0f;
		bool throttle = propThrottleDown?.GetValue( vehicle ) is true;

		if ( engineOn && !wasEngineOn )
		{
			if ( startEvent is not null )
				Sound.Play( startEvent, WorldPosition );
			smoothRpm = 0.08f;
		}
		else if ( !engineOn && wasEngineOn )
		{
			if ( stopEvent is not null )
				Sound.Play( stopEvent, WorldPosition );
			StopAllLoops();
		}

		wasEngineOn = engineOn;
		if ( !engineOn )
			return;

		float dt = MathF.Max( Time.Delta, 0.001f );
		int gear = propGear?.GetValue( vehicle ) is int g ? g : 0;
		if ( gear != lastGear && lastGear != 0 && gear != 0 )
			shiftDip = 0.12f;
		lastGear = gear;
		shiftDip = MathF.Max( 0f, shiftDip - dt );
		float shiftScale = shiftDip > 0f ? 0.65f : 1f;

		float normRpm = Math.Clamp( rawRpm / MathF.Max( MaxRpm, 1000f ), 0f, 1.15f );
		smoothRpm = smoothRpm.LerpTo( normRpm, 1f - MathF.Exp( -14f * dt ) );
		smoothLoad = smoothLoad.LerpTo( throttle ? 1f : 0f, 1f - MathF.Exp( -8f * dt ) );

		var pos = WorldPosition;

		// Crossfade adjacent RPM bands and sweep pitch continuously across each band.
		for ( int i = 0; i < bandEvents.Length; i++ )
		{
			var ev = bandEvents[i];
			if ( ev is null )
				continue;

			float center = BandCenters[i];
			float dist = MathF.Abs( smoothRpm - center );
			float weight = Math.Clamp( 1f - dist / 0.28f, 0f, 1f );

			// At low load/coasting above idle, blend into the offload layer.
			if ( i > 0 && offloadEvent is not null )
				weight *= MathX.Lerp( 0.45f, 1.0f, smoothLoad );

			if ( weight > 0.02f )
			{
				if ( !bandHandles[i].IsValid() || !bandHandles[i].IsPlaying )
					bandHandles[i] = Sound.Play( ev, pos );

				if ( bandHandles[i].IsValid() )
				{
					bandHandles[i].Position = pos;
					bandHandles[i].Volume = weight * shiftScale * MathX.Lerp( 0.65f, 1.0f, smoothRpm * 0.6f + smoothLoad * 0.4f );
					// Continuous pitch sweep relative to this band's center RPM.
					float pitchOffset = (smoothRpm - center) * 1.15f;
					bandHandles[i].Pitch = Math.Clamp( (1f + pitchOffset) * (shiftDip > 0f ? 0.92f : 1f), 0.72f, 1.55f );
				}
			}
			else if ( bandHandles[i].IsValid() )
			{
				bandHandles[i].Stop( 0.08f );
				bandHandles[i] = null;
			}
		}

		// Offload coasting / deceleration rumble when lifting off throttle at speed.
		if ( offloadEvent is not null )
		{
			float offloadWeight = (1f - smoothLoad) * Math.Clamp( (smoothRpm - 0.12f) * 2.2f, 0f, 1f ) * 0.75f;
			if ( offloadWeight > 0.02f )
			{
				if ( !offloadHandle.IsValid() || !offloadHandle.IsPlaying )
					offloadHandle = Sound.Play( offloadEvent, pos );

				if ( offloadHandle.IsValid() )
				{
					offloadHandle.Position = pos;
					offloadHandle.Volume = offloadWeight;
					offloadHandle.Pitch = Math.Clamp( 0.80f + smoothRpm * 0.65f, 0.75f, 1.45f );
				}
			}
			else if ( offloadHandle.IsValid() )
			{
				offloadHandle.Stop( 0.1f );
				offloadHandle = null;
			}
		}
	}

	void StopAllLoops()
	{
		for ( int i = 0; i < bandHandles.Length; i++ )
		{
			if ( bandHandles[i].IsValid() )
			{
				bandHandles[i].Stop( 0.15f );
				bandHandles[i] = null;
			}
		}

		if ( offloadHandle.IsValid() )
		{
			offloadHandle.Stop( 0.15f );
			offloadHandle = null;
		}
	}

	protected override void OnDisabled() => StopAllLoops();
	protected override void OnDestroy() => StopAllLoops();
}
