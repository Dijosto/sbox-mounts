import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct Skin : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D Occlusion;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Albedo = i.Sample( Color, i.Uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( i.Sample( Normal, i.Uv ).rg );
		o.AmbientOcclusion = i.Sample( Occlusion, i.Uv ).r;
		o.Roughness = 0.55;
	}
}
