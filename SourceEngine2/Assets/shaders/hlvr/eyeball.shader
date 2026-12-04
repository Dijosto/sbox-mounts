import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct Eyeball : ISurface
{
	[Srgb] Texture2D Color;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Albedo = i.Sample( Color, i.Uv ).rgb;
		o.Normal = i.Normal;
		o.Roughness = 0.18;
	}
}
