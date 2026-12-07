import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlagIf( "translucent", "Translucent" )]
public struct Panorama : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	[Feature, NoDepthTest] bool DisableZBuffering;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float OpacityScale = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float4 color = i.Sample( Color, uv );
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Unlit = true;
		o.Opacity = i.VertexTint.a * (Translucent ? color.a * OpacityScale : 1);
	}
}
