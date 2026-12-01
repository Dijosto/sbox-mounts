using Cyberpunk2077.Red;

namespace Cyberpunk2077;

/// <summary>
/// What a game material maps to in <c>shaders/cyberpunk2077.shader</c>. Pure data, so it can be worked out
/// on any thread; <see cref="MaterialConverter.Build"/> turns it into an engine material on the main thread.
/// </summary>
internal sealed class MaterialDescription
{
	public string Name;

	public RedResourceRef ColorMap;
	public RedResourceRef NormalMap;
	public RedResourceRef RoughnessMap;
	public RedResourceRef MetalnessMap;
	public RedResourceRef EmissiveMap;
	public RedResourceRef OpacityMap;
	public RedResourceRef MaskMap;

	/// <summary>
	/// Gradient lookup texture for <see cref="GradientMode"/>, unless <see cref="GradientPixels"/> is set.
	/// </summary>
	public RedResourceRef GradientMap;

	/// <summary>
	/// A gradient built from data (hair profiles): <see cref="GradientWidth"/> × 2 sRGB RGBA8 pixels.
	/// </summary>
	public byte[] GradientPixels;

	public const int GradientWidth = 64;

	public bool ColorSrgb = true;
	public bool EmissiveSrgb = true;
	public bool GradientSrgb = true;

	/// <summary>
	/// UV scale (xy) and offset (zw) for the color, roughness and metalness maps.
	/// </summary>
	public Vector4 ColorUv = new( 1, 1, 0, 0 );

	public Vector4 NormalUv = new( 1, 1, 0, 0 );
	public Vector3 Tint = Vector3.One;

	/// <summary>
	/// Roughness and metalness are lerp( x, y, map.r ).
	/// </summary>
	public Vector2 RoughnessRange = new( 0, 1 );

	public Vector2 MetalnessRange = new( 0, 0 );
	public float NormalStrength = 1;
	public Vector3 Emission;
	public float Opacity = 1;

	/// <summary>
	/// Alpha test reference, or 0 for no alpha test.
	/// </summary>
	public float AlphaTest;

	public bool Translucent;
	public bool TwoSided;

	/// <summary>
	/// 0: color map. 1: color map red looked up in the gradient. 2: hair, see the shader.
	/// </summary>
	public int GradientMode;
}
