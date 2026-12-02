namespace Cyberpunk2077;

/// <summary>
/// Plays a <see cref="CyberpunkWeapon"/>'s view model: its <see cref="WeaponSequence"/>s once each for
/// drawing, firing and reloading, the breathing idle between them, held at the shoulder or aimed down the sights, and
/// the sounds the game's clips trigger.
/// </summary>
[Hide]
public sealed class CyberpunkWeaponView : BaseWeaponModel
{
	string _sequence;
	bool _looping;
	bool _aiming;
	bool _hasSights;
	float _lastTime;
	TimeSince _sinceDeploy;
	IReadOnlyDictionary<string, (float Time, string Event)[]> _sounds;

	internal CyberpunkWeapon Weapon { get; set; }

	/// <summary>
	/// Whether the sights are raised: while aiming, if the arms have a pose for it.
	/// </summary>
	bool Sighted => _aiming && _hasSights;

	string Idle => Sighted ? "aim_idle" : "idle";

	protected override void OnStart()
	{
		_sounds = WeaponCatalog.SequenceSounds( Weapon.Definition );
		_hasSights = Renderer.Model?.AnimationNames.Contains( "aim_idle" ) == true;
		CyberpunkWeapon.FireFromMuzzle( this );
		OnDeploy();
	}

	public override void OnDeploy()
	{
		// Created on deploy and deployed again by the weapon: keep the draw that's starting
		if ( _sequence is "deploy" or "deploy_first" && _sinceDeploy < 0.1f ) return;

		var first = Weapon.FirstDeploy;
		Weapon.FirstDeploy = false;
		Play( first ? "deploy_first" : "deploy" );
		_sinceDeploy = 0;
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );

		// The flash is parented to the muzzle, but its particles are simulated in world space: keep them on the
		// muzzle as the view model recoils and sways
		if ( MuzzleGameObject.IsValid() )
		{
			foreach ( var effect in MuzzleGameObject.GetComponentsInChildren<ParticleEffect>( true ) )
				effect.LocalSpace = 1;
		}

		Play( Sighted ? "aim_fire" : "fire" );
	}

	public override void OnReloadStart() => Play( Weapon.Clip1 == 0 ? "reload_empty" : "reload", blend: true );

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || Renderer.SceneModel is null || _sequence is null ) return;

		var time = Renderer.Sequence.Time;
		if ( _sounds?.GetValueOrDefault( _sequence ) is { } sounds )
		{
			// A looping sequence that wrapped plays the events from its start again
			var from = time < _lastTime ? -1 : _lastTime;
			foreach ( var (at, name) in sounds )
				if ( at > from && at <= time ) WeaponSounds.Play( name, null, 0.6f );
		}

		_lastTime = time;

		if ( Weapon.IsAiming != _aiming )
		{
			_aiming = Weapon.IsAiming;
			WeaponSounds.Play( Weapon.Definition.Sound( _aiming ? "aim_enter" : "aim_exit" ), null, 0.6f );

			// Raise or lower the sights straight away when idle, otherwise once the draw, shot or reload is over
			if ( _looping && _hasSights ) Play( Idle, loop: true, blend: true );
		}

		if ( !_looping && Renderer.Sequence.IsFinished && !Weapon.IsReloading ) Play( Idle, loop: true, blend: true );
	}

	/// <param name="blend">Whether to blend in from the current pose, for sequences that don't start from it.</param>
	void Play( string sequence, bool loop = false, bool blend = false )
	{
		if ( !Renderer.IsValid() ) return;

		_sequence = sequence;
		_looping = loop;
		_lastTime = -1;
		Renderer.Sequence.Blending = blend;
		Renderer.Sequence.Looping = loop;
		Renderer.Sequence.Name = sequence;
		Renderer.Sequence.TimeNormalized = 0;

		// A switch only blends out of a sequence that was playing with blending on, so turn it back on for the next one
		Renderer.Sequence.Blending = true;
	}
}
