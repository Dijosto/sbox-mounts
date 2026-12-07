import sbox.surface.v1;
#include "sbox/view.slangh"
#include "color_adjustment.slangh"
#include "surface_layers.slangh"
#include "refraction.slangh"

public struct BottleVertex
{
	float2 Uv;
	float3 FromCenter;
	float3 BottleUp;
	float BackRadius;
	float3 LiquidTint;
}

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleLiquid : ISurface
{
	typealias Varyings = BottleVertex;
	[Srgb] Texture2D ColorA;
	Texture2D NormalA;
	[Srgb( false )] Texture2D LiquidMask;
	[Feature] bool NoLiquid;
	[Feature] bool UseTestValues;
	float3 TestGravityDir = float3( 0, 0, -1 );
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;

	float3 LiquidCenterOffset;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float LiquidLevelHeight;
	float LiquidLevelHeightDelta = 0.3;
	float3 LiquidLevelDownwardsMinMidMax = float3( -20, 0, 20 );
	float3 LiquidLevelSidewardsMinMidMax = float3( -20, 0, 20 );
	float3 LiquidLevelUpwardsMinMidMax = float3( -20, 0, 20 );
	float LiquidSharpness = 30;
	float LiquidWobbleScale = 0.01;
	float LiquidWobbleSpeed = 1;
	float LiquidWobbleWavelength = 1;
	float TestAgitation = 0.3;
	float LiquidBackOffset = 6;
	float LiquidBackFade;
	float LiquidBackCylinderOrSphere;
	float SurfaceTension = 0.5;
	float WaterLineStrength = 0.5;
	float LiquidColorHueShift;
	[Color] float3 LiquidColor = float3( 0.6, 0.4, 0.1 );
	float LiquidBrightness = 1;
	float LiquidRoughness = 0.3;
	float BrightenEmptyArea = 3;
	float MaskMinimum;
	float MaskMaximum = 1;
	float FresnelGlassThickness = 0.4;
	float GlassRefraction = 1.03;
	float LiquidRefraction = 0.75;
	float CubeRefractTransparency = 0.5;
	float CubeRefractLiquidTransparency = 0.5;
	float CubeRefractBrightness = 1;
	float RefractRoughnessMultiplier = 1;

	float3 LiquidUp( float alpha )
	{
		if ( UseTestValues )
			return any( TestGravityDir ) ? -normalize( TestGravityDir ) : float3( 0, 0, 1 );

		// The draw alpha stores the gravity direction as two four-bit coordinates.
		uint packed = uint( saturate( alpha ) * 255 );
		uint2 codes = uint2( packed & 15, packed >> 4 );
		float2 coordinates = float2( codes.x ? codes.x + 1 : 0, codes.y ? codes.y + 1 : 0 ) / 8.0 - 1;
		float angle = coordinates.x * 3.14159265;
		float2 circle = floor( float2( sin( angle ), cos( angle ) ) * 10000 ) * 0.0001;
		return -normalize( float3( coordinates.y, circle * sqrt( 1 - coordinates.y * coordinates.y ) ) );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings b )
	{
		b.Uv = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + v.Time * TexCoordScrollSpeed;
		if ( !NoLiquid )
			b.LiquidTint = AdjustHueSaturation( SrgbGammaToLinear( LiquidColor ), LiquidColorHueShift, 1 ) * LiquidBrightness;
		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		b.BottleUp = v.TangentU * v.ObjectTangent.z + v.TangentV * bitangent.z + v.Normal * v.ObjectNormal.z;
		float3 local = v.ObjectPosition - LiquidCenterOffset;
		float3 center = v.TangentU * dot( LiquidCenterOffset, v.ObjectTangent.xyz )
			+ v.TangentV * dot( LiquidCenterOffset, bitangent ) + v.Normal * dot( LiquidCenterOffset, v.ObjectNormal );
		b.FromCenter = v.Position - v.ObjectOrigin - center;
		b.BackRadius = length( float3( local.xy, local.z * LiquidBackCylinderOrSphere ) );
	}

	float WobbleHeight( float3 fromCenter, float3 up, float tilt, float normalUp, float grazing, float agitation, float time )
	{
		float strength = agitation * agitation + 0.01;
		float orientation = lerp( 0.5, 1, abs( tilt ) );
		float2 down = Vector3WsToVs( -up ).xy;
		down *= rsqrt( max( dot( down, down ), 1e-12 ) );
		float2 position = Vector3WsToVs( fromCenter ).xy;
		float2 uv = float2( dot( position, float2( down.y, -down.x ) ), dot( position, down ) )
			* (LiquidWobbleWavelength * orientation * lerp( 0.2, 0.6, strength ));
		float phase = 3 * time * floor( LiquidWobbleSpeed * 200 );

		float4 waves = uv.x * float4( -1.24211, 2.8211, -3.24211, 3.74211 )
			+ uv.y * float4( 1.142074, 2.92074, -3.642074, -3.642074 )
			+ phase * float4( 0.034, 0.044, 0.024, 0.029 );
		float crest = dot( exp( sin( waves ) - 1 ), float4( strength / 8, 1.0 / 3, strength / 9, strength / 9 ) );
		float4 ripples = uv.x * float4( -8.74211, 13.74211, -23.74211, 31.74211 )
			+ uv.y * float4( 13.642074, 14.642074, -13.642074, -20.642074 )
			+ phase * float4( 0.104, -0.104, 0.104, -0.104 );
		crest *= exp( (1 - normalUp) * dot( sin( ripples ), float4( 0.14, 0.13, 0.1, 0.08 ) ) );
		return crest * LiquidWobbleScale * strength * strength * orientation * 15 * (1.5 - grazing) - strength * 0.25;
	}

	float Fill( SurfaceInput<Varyings> i, float mask, float grazing, float3 normal, inout float roughness, out float waterline )
	{
		float3 up = LiquidUp( i.VertexTint.a );
		float tilt = dot( normalize( i.Varyings.BottleUp ), up );
		float3 levels = lerp( LiquidLevelDownwardsMinMidMax, LiquidLevelSidewardsMinMidMax, saturate( tilt + 1 ) );
		levels = lerp( levels, LiquidLevelUpwardsMinMidMax, saturate( tilt ) );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, SrgbGammaToLinear( i.VertexTint.rgb ), ModelTintAmount );
		float fill = LiquidLevelHeight * lerp( 1 - LiquidLevelHeightDelta, 1, tint.r );
		float height = lerp( lerp( levels.x, levels.y, saturate( 2 * fill ) ), levels.z, saturate( 2 * fill - 1 ) );
		float viewUp = dot( i.View, up );
		float normalUp = length( normal * up );
		float time = frac( (i.Time + tint.r) / 200 ) * 200;
		height += WobbleHeight( i.Varyings.FromCenter, up, tilt, normalUp, grazing, UseTestValues ? TestAgitation : tint.b, time );
		float meniscus = (grazing * lerp( 0.25, 1, normalUp ) + 0.8 * pow( grazing, 5 )) * SurfaceTension;
		float tiltOffset = min( 0.3, saturate( 1 - abs( up.z ) ) ) * (grazing - 0.2) * 1.5;
		float distance = dot( i.Varyings.FromCenter, up ) - height - meniscus + 0.05 * abs( viewUp ) - tiltOffset;
		float sharpness = LiquidSharpness * mask * lerp( 1, 0.2, pow( roughness, 1.5 ) );
		float face = (1 - grazing) * (1 - grazing);
		waterline = (1 - saturate( abs( distance - 0.05 ) * face * sharpness )) * face * WaterLineStrength;
		float front = 1 - saturate( distance * sharpness * 0.25 );
		float depth = 1.5 * LiquidBackOffset * pow( saturate( viewUp ), 2 ) * (1 - grazing) * i.Varyings.BackRadius;
		float back = 1 - saturate( (distance - depth) * sharpness * 0.125 );
		// Only the visible liquid surface and the meniscus change the glass roughness.
		float surface = saturate( (back - front) * 2 );
		float rim = (1 - saturate( abs( distance - 0.09 ) * face * sharpness )) * face * WaterLineStrength;
		roughness = lerp( lerp( roughness, saturate( LiquidRoughness ), surface ), 0.75, rim * 2 );
		back *= 1 - saturate( distance / max( depth, 1e-5 ) ) * LiquidBackFade * 0.5;
		return mask * saturate( waterline + front + back );
	}

	float3 MaterialLayers( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( ColorA, i.Varyings.Uv );
		float3 packed = i.Sample( NormalA, i.Varyings.Uv ).rgb;
		float mask = saturate( (i.Sample( LiquidMask, i.Varyings.Uv ).r - MaskMinimum) / (MaskMaximum + 0.001) );
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		float grazing = 1 - saturate( dot( i.View, o.Normal ) );
		float edge = saturate( 2 * (grazing - FresnelGlassThickness) );
		float waterline = 0;
		o.Roughness = packed.b;
		float fill = NoLiquid ? 0 : Fill( i, mask, grazing, o.Normal, o.Roughness, waterline );
		float3 tint = i.Varyings.LiquidTint * (1 - saturate( waterline ));
		o.Albedo = color.rgb * lerp( 1, 0.2, edge * mask ) * lerp( 1, tint, fill );
		o.Albedo *= 1 + BrightenEmptyArea * (mask - fill);
		o.Metalness = color.a;
		return float3( mask, fill, packed.b );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		MaterialLayers( i, o );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float3 layers = MaterialLayers( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight lit = lighting.LightMaterial( o );
		float eta = lerp( GlassRefraction, LiquidRefraction, layers.y );
		float3 probeNormal = RefractionProbeNormal( i.View, o.Normal, eta );
		float3 environment = lighting.Environment( probeNormal, saturate( layers.z * RefractRoughnessMultiplier ) );
		float transmission = layers.x * lerp( CubeRefractTransparency, CubeRefractLiquidTransparency, layers.y );
		float grazing = 1 - saturate( dot( i.View, o.Normal ) );
		float3 tint = lerp( o.Albedo * lerp( 1.25, 0.75, grazing ), 1, saturate( transmission - 1 ) );
		float3 refracted = environment * tint * CubeRefractBrightness;
		lit.DiffuseColor = lerp( lit.DiffuseColor, refracted, saturate( transmission ) );
		o.Emission += refracted * saturate( transmission );
		float3 color = lit.Color( o );
		if ( lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, 1 );
	}
}
