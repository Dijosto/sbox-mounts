namespace Cyberpunk2077;

/// <summary>
/// Plays a <see cref="CyberpunkWeapon"/>'s view model: its <see cref="WeaponSequence"/>s once each for
/// drawing, firing and reloading, the loop between them for how the holder is moving (still, walking, jogging,
/// sprinting or in the air), held at the shoulder or aimed down the sights, and the sounds the game's clips trigger.
/// </summary>
[Hide]
public sealed class CyberpunkWeaponView : BaseWeaponModel
{
	enum Gait { Still, Walk, Jog, Sprint, Airborne }

	/// <summary>
	/// How long a change in how the holder moves has to last before the arms follow it, so speeds hovering at a
	/// threshold don't flick between loops.
	/// </summary>
	const float GaitSettleTime = 0.12f;

	/// <summary>
	/// Slower than this (inches a second, across the ground) is standing still.
	/// </summary>
	const float StillSpeed = 40;

	string _sequence;
	bool _looping;
	bool _aiming;
	bool _hasSights;
	float _lastTime;
	TimeSince _sinceDeploy;
	Gait _gait;
	Gait _pendingGait;
	TimeSince _sincePendingGait;
	IReadOnlyDictionary<string, (float Time, string Event)[]> _sounds;

	internal CyberpunkWeapon Weapon { get; set; }

	/// <summary>
	/// Whether the sights are raised: while aiming, if the arms have a pose for it.
	/// </summary>
	bool Sighted => _aiming && _hasSights;

	/// <summary>
	/// The loop for how the holder is moving, if the model has it, else the one for standing still.
	/// </summary>
	string Loop
	{
		get
		{
			var loop = Sighted
				? _gait is Gait.Still or Gait.Airborne ? "aim_idle" : "aim_walk"
				: _gait switch { Gait.Walk => "walk", Gait.Jog => "jog", Gait.Sprint => "sprint", Gait.Airborne => "fall", _ => "idle" };

			return Has( loop ) ? loop : Sighted ? "aim_idle" : "idle";
		}
	}

	bool Has( string sequence ) => Renderer.Model?.AnimationNames.Contains( sequence ) == true;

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

		// A shot part way through raising or lowering the sights eases into the aim it fires from
		Play( Sighted ? "aim_fire" : "fire", blend: IsTransition( _sequence ) );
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

			// Raise or lower the sights straight away when idle, moving, shooting or jumping, turn back when already on
			// the way, otherwise do it once the draw or reload is over
			if ( _looping && _hasSights ) Settle();
			else if ( IsInterruptible( _sequence ) && _hasSights ) Play( Sighted ? "aim_in" : "aim_out", blend: true );
			else if ( IsTransition( _sequence ) ) Play( Sighted ? "aim_in" : "aim_out", blend: true, from: 1 - Renderer.Sequence.TimeNormalized );
		}

		UpdateGait();

		if ( !_looping && Renderer.Sequence.IsFinished && !Weapon.IsReloading ) Settle();
	}

	/// <summary>
	/// Follow how the holder moves: into or out of a sprint through its own clips, off the ground and back onto it with
	/// a jump and a landing, between the other loops by blending. Only from a loop; a shot, reload or draw finishes
	/// first and then settles into the loop that fits.
	/// </summary>
	void UpdateGait()
	{
		var gait = CurrentGait();
		if ( gait != _pendingGait )
		{
			_pendingGait = gait;
			_sincePendingGait = 0;
		}

		if ( gait == _gait || _sincePendingGait < GaitSettleTime ) return;

		var was = _gait;
		_gait = gait;
		if ( !_looping ) return;

		if ( !Sighted && gait == Gait.Airborne && Has( "jump" ) ) Play( "jump", blend: true );
		else if ( !Sighted && was == Gait.Airborne && Has( "land" ) ) Play( "land", blend: true );
		else if ( !Sighted && gait == Gait.Sprint && Has( "sprint_in" ) ) Play( "sprint_in", blend: true );
		else if ( !Sighted && was == Gait.Sprint && Has( "sprint_out" ) ) Play( "sprint_out", blend: true );
		else Play( Loop, loop: true, blend: true );
	}

	/// <summary>
	/// Sprinting is the player's run, faster than their walk; walking is slower, as crouched.
	/// </summary>
	Gait CurrentGait()
	{
		if ( Weapon.Owner is not { } owner ) return Gait.Still;
		if ( owner.IsAirborne && !owner.IsClimbing && !owner.IsSwimming ) return Gait.Airborne;

		var speed = owner.Velocity.WithZ( 0 ).Length;
		if ( speed < StillSpeed ) return Gait.Still;
		if ( speed > (owner.WalkSpeed + owner.RunSpeed) / 2 ) return Gait.Sprint;
		return speed > (owner.DuckedSpeed + owner.WalkSpeed) / 2 ? Gait.Jog : Gait.Walk;
	}

	static bool IsTransition( string sequence ) => sequence is "aim_in" or "aim_out";

	/// <summary>
	/// One-shots that give way to raising or lowering the sights: shots, and the moves between the movement loops.
	/// </summary>
	static bool IsInterruptible( string sequence ) => sequence is "fire" or "aim_fire" or "jump" or "land" or "sprint_in" or "sprint_out";

	/// <summary>
	/// Rest in the loop that matches the sights and how the holder moves, raising or lowering the sights first if the
	/// last sequence left them otherwise.
	/// </summary>
	void Settle()
	{
		var endsSighted = _sequence is "aim_in" or "aim_idle" or "aim_walk" or "aim_fire";
		if ( !_hasSights || Sighted == endsSighted ) Play( Loop, loop: true, blend: true );
		else Play( Sighted ? "aim_in" : "aim_out", blend: true );
	}

	/// <param name="blend">Whether to blend in from the current pose, for sequences that don't start from it.</param>
	/// <param name="from">How far into the sequence to start, from 0 to 1.</param>
	void Play( string sequence, bool loop = false, bool blend = false, float from = 0 )
	{
		if ( !Renderer.IsValid() ) return;

		_sequence = sequence;
		_looping = loop;
		_lastTime = -1;
		Renderer.Sequence.Blending = blend;
		Renderer.Sequence.Looping = loop;
		Renderer.Sequence.Name = sequence;
		Renderer.Sequence.TimeNormalized = from;

		// A switch only blends out of a sequence that was playing with blending on, so turn it back on for the next one
		Renderer.Sequence.Blending = true;
	}
}
