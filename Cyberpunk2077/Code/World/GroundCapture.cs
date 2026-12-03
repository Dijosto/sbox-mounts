namespace Cyberpunk2077;

/// <summary>
/// The terrain around the camera seen from straight above, for the meshes that meet it to blend into it: its colour
/// and depth, captured orthographically from only what's tagged <see cref="Tag"/>. Shaders read it through scene-wide
/// attributes (cyberpunk2077_common.slang), and blend where an object sets <see cref="BlendAttribute"/>.
/// </summary>
/// <remarks>
/// The colour is the terrain's albedo, unlit: the capture renders in the albedo debug mode, which the city's shaders
/// output before lighting. Each capture goes into the pair of textures not being shown, and is shown from the next
/// update, so nothing reads a texture while it's drawn into.
/// </remarks>
internal sealed class GroundCapture : IDisposable
{
	public const string Tag = "cp2077_ground";
	public const string BlendAttribute = "Cp2077GroundBlend";

	const int Resolution = 1024;

	/// <summary>
	/// The captured square's side, about 25 cm a texel.
	/// </summary>
	const float Extent = 256 * RedSpace.MetersToInches;

	/// <summary>
	/// How far above the camera the capture looks down from, and how far below that it sees.
	/// </summary>
	const float Above = 300 * RedSpace.MetersToInches;
	const float Reach = 1000 * RedSpace.MetersToInches;

	/// <summary>
	/// Recapture once the camera is this far from the last one's middle, or this many seconds after it: terrain streams
	/// in after the camera arrives.
	/// </summary>
	const float RecaptureDistance = Extent / 8;
	const float RecaptureInterval = 2;

	/// <summary>
	/// How far up a mesh the ground fades into it.
	/// </summary>
	const float BlendHeight = 0.5f * RedSpace.MetersToInches;

	readonly Scene _scene;
	readonly GameObject _host;
	readonly CameraComponent _camera;

	Texture _color, _depth;
	Texture _shownColor, _shownDepth;
	Transform _captured;
	Transform? _pending;
	TimeSince _sinceCapture;

	bool _failed;

	public GroundCapture( GameObject parent )
	{
		_scene = parent.Scene;
		_host = new GameObject( parent, true, "Ground Capture" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };

		// Disabled: it renders only when asked
		_camera = _host.AddComponent<CameraComponent>( false );
		_camera.IsMainCamera = false;
		_camera.Orthographic = true;
		_camera.OrthographicHeight = Extent;
		_camera.ZNear = 10;
		_camera.ZFar = Above + Reach;
		_camera.ClearFlags = ClearFlags.All;
		_camera.BackgroundColor = Color.Transparent;
		_camera.EnablePostProcessing = false;
		_camera.DisableAntiAliasing = true;
		_camera.DebugMode = SceneCameraDebugMode.Albedo;
		_camera.RenderTags.Add( Tag );
	}

	public void Update( Vector3 camera )
	{
		if ( _failed ) return;

		if ( _pending is { } shown )
		{
			_pending = null;
			Show( shown );
		}

		var moved = camera.WithZ( 0 ).Distance( _captured.Position.WithZ( 0 ) );
		if ( _shownColor is not null && moved < RecaptureDistance && _sinceCapture < RecaptureInterval ) return;

		// On whole texels, so the ground doesn't shimmer as the capture follows the camera
		var texel = Extent / Resolution;
		var position = new Vector3( MathF.Round( camera.x / texel ) * texel, MathF.Round( camera.y / texel ) * texel, camera.z + Above );
		_host.WorldTransform = new Transform( position, Rotation.LookAt( Vector3.Down, Vector3.Forward ) );

		_color ??= Texture.CreateRenderTarget( "cp2077 ground colour", ImageFormat.RGBA16161616F, new Vector2( Resolution ) );
		// Not through the render target shorthand: that makes every target writable from compute shaders, which a depth
		// format can't be (the driver crashes creating it)
		_depth ??= Texture.CreateRenderTarget().WithFormat( ImageFormat.D32FS8 ).WithSize( Resolution, Resolution ).WithUAVBinding( false ).Create( "cp2077 ground depth" );

		// Turned off for good if the engine won't render it, rather than failing the streamer's every update
		try
		{
			if ( !_camera.RenderToTexture( _color, _depth, default ) ) return;
		}
		catch ( ArgumentException e )
		{
			Log.Warning( e, "Couldn't capture the ground; meshes won't blend into it" );
			_failed = true;
			return;
		}

		_sinceCapture = 0;
		_captured = _host.WorldTransform;
		_pending = _captured;
	}

	/// <summary>
	/// Hand the latest capture to the shaders, and draw the next into the pair it replaces.
	/// </summary>
	void Show( Transform capture )
	{
		(_shownColor, _color) = (_color, _shownColor);
		(_shownDepth, _depth) = (_depth, _shownDepth);

		var rotation = capture.Rotation;
		var attributes = _scene.RenderAttributes;
		attributes.Set( "Cp2077GroundColor", _shownColor );
		attributes.Set( "Cp2077GroundDepth", _shownDepth );
		attributes.Set( "Cp2077GroundOrigin", new Vector4( capture.Position, 1 ) );
		attributes.Set( "Cp2077GroundRight", new Vector4( rotation.Right, Extent ) );
		attributes.Set( "Cp2077GroundUp", new Vector4( rotation.Up, Extent ) );
		attributes.Set( "Cp2077GroundForward", new Vector4( rotation.Forward, BlendHeight ) );
		attributes.Set( "Cp2077GroundDepthRange", new Vector4( _camera.ZNear, _camera.ZFar, 1f / Resolution, 0 ) );
	}

	public void Dispose()
	{
		// Nothing blends without an origin, and the scene's attributes mustn't keep pointing at freed textures: every
		// camera binds them, whether or not anything samples them
		var attributes = _scene.RenderAttributes;
		attributes.Set( "Cp2077GroundOrigin", Vector4.Zero );
		attributes.Set( "Cp2077GroundColor", Texture.Black );
		attributes.Set( "Cp2077GroundDepth", Texture.Black );

		_host.Destroy();
		_color?.Dispose();
		_depth?.Dispose();
		_shownColor?.Dispose();
		_shownDepth?.Dispose();
	}
}
