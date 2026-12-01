namespace Cyberpunk2077;

/// <summary>
/// Plays a <see cref="CyberpunkWeapon"/>'s view model: its <see cref="WeaponSequence"/>s once each for
/// drawing, firing and reloading, the breathing idle between them, and the sounds the game's clips trigger.
/// </summary>
[Hide]
public sealed class CyberpunkWeaponView : BaseWeaponModel
{
	string _sequence;
	bool _looping;
	float _lastTime;
	TimeSince _sinceDeploy;
	IReadOnlyDictionary<string, (float Time, string Event)[]> _sounds;

	internal CyberpunkWeapon Weapon { get; set; }

	protected override void OnStart()
	{
		_sounds = WeaponCatalog.SequenceSounds( Weapon.Definition );

		// Shots and effects come from the muzzle
		if ( Renderer.Model?.Bones.AllBones.FirstOrDefault( b => b.Name.EndsWith( "/fx_muzzle", StringComparison.Ordinal ) ) is { } muzzle )
			MuzzleGameObject = Renderer.GetBoneObject( muzzle );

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
		Play( "fire" );
	}

	public override void OnReloadStart() => Play( Weapon.Clip1 == 0 ? "reload_empty" : "reload" );

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || _sequence is null ) return;

		var time = Renderer.Sequence.Time;
		if ( _sounds?.GetValueOrDefault( _sequence ) is { } sounds )
		{
			// A looping sequence that wrapped plays the events from its start again
			var from = time < _lastTime ? -1 : _lastTime;
			foreach ( var (at, name) in sounds )
				if ( at > from && at <= time ) WeaponSounds.Play( name, WorldPosition, 0.6f );
		}

		_lastTime = time;
		if ( !_looping && Renderer.Sequence.IsFinished && !Weapon.IsReloading ) Play( "idle", loop: true );
	}

	void Play( string sequence, bool loop = false )
	{
		if ( !Renderer.IsValid() ) return;

		_sequence = sequence;
		_looping = loop;
		_lastTime = -1;
		Renderer.Sequence.Looping = loop;
		Renderer.Sequence.Name = sequence;
		Renderer.Sequence.TimeNormalized = 0;
	}
}
