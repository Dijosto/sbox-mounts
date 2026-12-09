import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), Translucent, Blend( BlendMode.Alpha ), ShaderFlag( "translucent" )]
public struct Sticker : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	[Srgb] Texture2D EffectMask;
	Texture2D Normal;
	[Srgb] TextureCube CubeMapReflect;
	[Srgb] Texture2D BackgroundEffectPattern;
	[Srgb] Texture2D BackgroundEffectNoise;
	Texture2D BackgroundEffectNormal;
	[Srgb] Texture2D AccentEffectPattern;
	[Srgb] Texture2D AccentEffectNoise;
	Texture2D AccentEffectNormal;
	[Feature] bool HologramLookupTexture;
	[Srgb] Texture2D BackgroundHologramLookup;
	[Srgb] Texture2D AccentHologramLookup;
	float NormalStrength = 1;
	float SpecularIntensity = 1;
	float DiffuseLightingStrength = 0.75;
	float MipSharpness = 1;
	float CubeMapStrength = 1;
	float4 BackgroundEffectMask = float4( 1, 0, 0, 0 );
	float BackgroundBlendSharpness = 40;
	float BackgroundColorAmount = 1;
	float BackgroundEffectPatternParallax;
	float BackgroundEffectMaskWithPattern;
	float BackgroundEffectMaskWithNoise;
	float BackgroundEffectNormalTiling = 1;
	float BackgroundEffectNormalStrength = 0.05;
	float BackgroundHologramStrength = 0.6;
	float BackgroundHologramPatternOffset = 0.5;
	float BackgroundHologramNoiseOffset = 2;
	float BackgroundCubeMapEffectStrength = 10;
	float4 BackgroundEffectCubeMapTint = float4( 1, 1, 1, 1 );
	float BackgroundEffectCubemapDiffuseTint;
	float4 AccentEffectMask = float4( 1, 0, 0, 0 );
	float AccentEffectPatternParallax;
	float AccentEffectMaskWithPattern;
	float AccentEffectMaskByLuminance = 1;
	float AccentEffectMaskWithNoise;
	float AccentEffectNormalTiling = 1;
	float AccentEffectNormalStrength = 0.05;
	float AccentHologramStrength = 0.6;
	float AccentHologramPatternOffset = 0.5;
	float AccentHologramNoiseOffset = 2;
	float AccentCubeMapEffectStrength = 10;
	float4 AccentEffectCubeMapTint = float4( 1, 1, 1, 1 );

	float3 ReadNormal( float4 texel, float strength )
	{
		float3 n = ComputeNormalFromRGTexture( texel.ag );
		return normalize( float3( n.xy * strength, n.z ) );
	}

	float MaskWeight( float mask, float pattern, float noise, float patternAmount, float noiseAmount )
	{
		float p = lerp( 1 - pattern * mask, pattern * mask, patternAmount * 0.5 + 0.5 );
		float n = lerp( 1 - noise * mask, noise * mask, noiseAmount * 0.5 + 0.5 );
		return 4 * mask * p * n;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;
		float mipScale = exp2( -MipSharpness );
		float4 color = i.SampleGrad( Color, uv, i.UvDdx * mipScale, i.UvDdy * mipScale );
		float4 mask = i.SampleGrad( EffectMask, uv, i.UvDdx * mipScale, i.UvDdy * mipScale );
		float bg = saturate( dot( mask, BackgroundEffectMask ) * BackgroundBlendSharpness );
		float3 diffuse = color.rgb * lerp( 1, length( uv - 0.5 ) * 1.5 * BackgroundColorAmount, bg );
		float accent = dot( mask, AccentEffectMask ) * lerp( 1, dot( diffuse, float3( 0.2125, 0.7154, 0.0721 ) ), AccentEffectMaskByLuminance );

		float2 parallax = -float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) ) / (dot( i.View, i.Normal ) + 0.4);
		float bp = i.Sample( BackgroundEffectPattern, uv + parallax * BackgroundEffectPatternParallax ).r;
		float ap = i.Sample( AccentEffectPattern, uv + parallax * AccentEffectPatternParallax ).r;
		float bn = i.Sample( BackgroundEffectNoise, uv ).r;
		float an = i.Sample( AccentEffectNoise, uv ).r;
		float a = MaskWeight( accent, ap, an, AccentEffectMaskWithPattern, AccentEffectMaskWithNoise );
		float effect = saturate( a + MaskWeight( bg, bp, bn, BackgroundEffectMaskWithPattern, BackgroundEffectMaskWithNoise ) );

		float3 baseNormal = ReadNormal( i.Sample( Normal, uv ), NormalStrength );
		float3 bgNormal = ReadNormal( i.SampleGrad( BackgroundEffectNormal, uv * BackgroundEffectNormalTiling, i.UvDdx * BackgroundEffectNormalTiling * 0.25, i.UvDdy * BackgroundEffectNormalTiling * 0.25 ), BackgroundEffectNormalStrength );
		float3 accentNormal = ReadNormal( i.SampleGrad( AccentEffectNormal, uv * AccentEffectNormalTiling, i.UvDdx * AccentEffectNormalTiling * 0.25, i.UvDdy * AccentEffectNormalTiling * 0.25 ), AccentEffectNormalStrength );
		o.Normal = TransformNormal( baseNormal, i.Normal, i.TangentU, i.TangentV );
		float3 foilNormal = TransformNormal( normalize( baseNormal + lerp( bgNormal, accentNormal, a ) ), i.Normal, i.TangentU, i.TangentV );
		float3 direction = lerp( reflect( -i.View, o.Normal ), reflect( -i.View, foilNormal ), effect );
		float3 cube = i.Sample( CubeMapReflect, direction ).rgb;
		float horizon = direction.z - direction.y / 3;
		cube += 0.25 * pow( saturate( 1 - abs( horizon ) ), 10 ) * saturate( -400 * horizon );
		float peak = max( cube.r, max( cube.g, cube.b ) );
		float phase = sqrt( 1 - saturate( dot( i.View, foilNormal ) ) ) * 20;
		phase += lerp( bp * bg, ap * accent, a ) * lerp( BackgroundHologramPatternOffset, AccentHologramPatternOffset, a );
		phase += lerp( bn * bg, an * accent, a ) * lerp( BackgroundHologramNoiseOffset, AccentHologramNoiseOffset, a );
		float3 foilColor;
		if ( HologramLookupTexture )
		{
			float2 coord = float2( frac( phase ), 0.5 );
			float3 lookup = lerp( i.Sample( BackgroundHologramLookup, coord ).rgb, i.Sample( AccentHologramLookup, coord ).rgb, a );
			// The lookup supplies the hue. The reflection supplies its saturation and brightness.
			float low = min( lookup.r, min( lookup.g, lookup.b ) );
			float chroma = max( lookup.r, max( lookup.g, lookup.b ) ) - low;
			float3 hue = chroma > 0 ? (lookup - low) / chroma : float3( 1, 0, 0 );
			float floorValue = min( cube.r, min( cube.g, cube.b ) );
			foilColor = lerp( floorValue, peak, hue );
		}
		else
		{
			phase += peak * 2;
			float3 hue = saturate( abs( frac( phase + float3( 0, 2.0/3, 1.0/3 ) ) * 6 - 3 ) - 1 );
			foilColor = hue * peak * 0.5 * saturate( sin( phase * 5 ) + 0.5 );
		}
		float facing = saturate( dot( i.View, o.Normal ) );
		float hologram = effect * facing * lerp( BackgroundHologramStrength, AccentHologramStrength, a );
		cube = lerp( cube, foilColor, hologram );
		cube *= lerp( 1, 0.25, facing ) * lerp( CubeMapStrength, lerp( BackgroundCubeMapEffectStrength, AccentCubeMapEffectStrength, a ), effect );
		cube *= lerp( 1, lerp( BackgroundEffectCubeMapTint.rgb, AccentEffectCubeMapTint.rgb, a ), effect );
		o.Emission = cube * lerp( 1, color.rgb, BackgroundEffectCubemapDiffuseTint );
		o.Albedo = diffuse * (1 - a) * DiffuseLightingStrength;
		o.SpecularScale = SpecularIntensity;
		o.Opacity = color.a;
	}
};
