using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record RequestGestureSetup( string Mesh, string Draw, string Begin, string End, float DrawSpeed, float Speed, float Variation, string[] Lines ) : WeaponSetup
{
	internal sealed record PetitionData( Vector3 Offset, float Reach, float Radius, string WritingSound, int Capacity );
	public float? AskTime { get; init; }
	public PetitionData Petition { get; init; }

	public override Weapon Create( GameObject root, string mount )
	{
		float Seconds( string clip ) => Clip.Load( $"mount://{mount}/{Mesh}/{clip}.anim" ).Duration;
		SoundFile Sample( string path ) => SoundFile.Load( $"mount://{mount}/sounds/{path}.vsnd" );
		RequestGesture.SpeechLine Speech( string path )
		{
			var sample = Application.IsHeadless ? null : Sample( path );
			sample?.Preload();
			var duration = sample is { IsLoaded: true } ? sample.Duration
				: ((Base.GameMount)Sandbox.Mounting.Directory.Get( mount )).ReadSampleDuration( path );
			return new( sample, duration );
		}
		RequestGesture weapon;
		if ( Petition is { } data )
		{
			var board = root.AddComponent<PetitionClipboard>();
			var clip = Clip.Load( $"mount://{mount}/{Mesh}/GetSignature.anim" );
			board.SignTime = Weapon.FireTweenDuration + clip.Duration / Speed;
			board.WriteTime = Weapon.FireTweenDuration + Base.AnimationNotify.TimeOf( clip, "Notify_PetitionSigned" ) / Speed;
			board.FireOffset = data.Offset.WithY( -data.Offset.y ) * Units.InchesPerUnit;
			board.Reach = data.Reach * Units.InchesPerUnit;
			board.AskRadius = data.Radius * Units.InchesPerUnit;
			board.Capacity = data.Capacity;
			board.HandsWeapon = GameObject.GetPrefab( $"mount://{mount}/entities/weapons/Inventory/HandsWeapon.prefab" );
			var hands = board.HandsWeapon.GetComponent<Hands>();
			board.HandPrefab = hands.ViewModelPrefab;
			board.HandOffset = hands.ViewOffset;
			board.Finger = hands.SingleGesture;
			board.Insult = Speech( "DudeDialog/dude_fuckyou" );
			board.Writing = Sample( data.WritingSound );
			board.Thanks = Speech( "DudeDialog/dude_thanks2" );
			board.Replies = new[] { "wm_signpetition", "wm_imsorry", "wm_dontsignpetition", "wm_buzzoffcreep" }
				.Select( name => Speech( $"WMaleDialog/{name}" ) ).ToArray();
			weapon = board;
		}
		else weapon = root.AddComponent<RequestGesture>();
		weapon.UsesAmmo = false;
		weapon.DeployTime = Seconds( Draw ) / DrawSpeed;
		float endDuration = End is null ? 0 : Seconds( End ) / Speed;
		weapon.GestureDuration = Seconds( Begin ) / Speed + endDuration;
		weapon.PrimaryDelay = AskTime is float time ? time + Weapon.FireTweenDuration + endDuration : 0;
		weapon.SpeedVariation = Variation / Speed;
		weapon.Lines = Lines.Select( Speech ).ToArray();
		return weapon;
	}
}
