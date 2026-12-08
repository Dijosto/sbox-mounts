using Sandbox.Rendering;

namespace Doom;

public sealed class EpisodeEnding : Component
{
	[Property] public bool Scroll { get; set; }
	[Property] public SoundEvent TitleSound { get; set; }
	[Property] public string PicturePath { get; set; }
	private Texture picture;
	private bool dismissed;
	private TimeSince age = 0;
	private Texture panorama, title;
	private int titleFrame = -1;

	internal static bool Exit( Component trigger, string destination, string endPicture, bool scroll = false, SoundEvent titleSound = null )
	{
		if ( !Networking.IsHost || trigger.GetComponentInParent<MapInstance>() is not { IsLoaded: true, UseMapFromLaunch: true } ) return false;
		if ( !string.IsNullOrEmpty( destination ) )
		{
			LaunchArguments.Map = destination;
			Game.Load( Game.Ident, keepClients: true );
			return true;
		}
		if ( string.IsNullOrEmpty( endPicture ) ) return false;
		if ( trigger.Scene.GetAllComponents<EpisodeEnding>().Any() ) return true;
		var screen = trigger.Scene.CreateObject();
		screen.Name = "Episode ending";
		var ending = screen.AddComponent<EpisodeEnding>();
		ending.PicturePath = endPicture;
		ending.Scroll = scroll;
		ending.TitleSound = titleSound;
		if ( Networking.IsActive ) screen.NetworkSpawn();
		return true;
	}

	protected override void OnUpdate()
	{
		if ( dismissed || Application.IsHeadless || !Scene.Camera.IsValid() ) return;
		if ( picture is not null && Input.Pressed( "use" ) ) { dismissed = true; return; }
		picture ??= Texture.Load( PicturePath, false );
		if ( picture is not { IsError: false, Height: > 0 } ) return;
		using var painter = Scene.Camera.BeginOverlay();
		var bounds = painter.Bounds;
		float scale = System.MathF.Min( bounds.Height / (picture.Height * 1.2f), bounds.Width / 320f );
		var size = new Vector2( picture.Width, picture.Height * 1.2f ) * scale;
		painter.Fill = Color.Black;
		painter.Rect( bounds );
		var origin = bounds.Center - size / 2;
		if ( Scroll )
		{
			int tic = (int)(age * 35);
			panorama ??= LoadSibling( "pfub2" );
			if ( panorama is { IsError: false } )
			{
				float shift = System.Math.Clamp( (tic - 230) / 2, 0, 320 ) / 320f;
				origin.x += shift * (picture.Width + panorama.Width) * 0.5f * scale;
				var otherSize = new Vector2( panorama.Width, panorama.Height * 1.2f ) * scale;
				painter.Texture( panorama, new Rect( origin - Vector2.Right * otherSize.x, otherSize ), Color.White, FilterMode.Point );
			}
			painter.Texture( picture, new Rect( origin, size ), Color.White, FilterMode.Point );
			if ( tic < 1130 ) return;
			int frame = System.Math.Clamp( (tic - 1180) / 5, 0, 6 );
			if ( frame != titleFrame )
			{
				if ( frame > 0 && TitleSound is not null && Sound.Play( TitleSound ) is { } sound ) sound.SpacialBlend = 0;
				title = LoadSibling( $"end{frame}" );
				titleFrame = frame;
			}
			if ( title is { IsError: false } )
			{
				var titleSize = new Vector2( title.Width, title.Height * 1.2f ) * scale;
				painter.Texture( title, new Rect( bounds.Center - new Vector2( 52, 32 * 1.2f ) * scale, titleSize ), Color.White, FilterMode.Point );
			}
			return;
		}
		painter.Texture( picture, new Rect( origin, size ), Color.White, FilterMode.Point );
	}

	private Texture LoadSibling( string name ) => Texture.Load( PicturePath[..(PicturePath.LastIndexOf( '/' ) + 1)] + name + ".vtex", false );
}
