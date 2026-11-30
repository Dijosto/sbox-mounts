float4 ShadeRvSurface( Material m, float3 diffuse, float3 ambient, float3 specularStrength = float3( 1, 1, 1 ), bool screenAo = true )
{
	Decals::Apply( m.WorldPosition, m );
	CombinerInput surface = ShadingModelStandard::MaterialToCombinerInput( m );
	surface.vSpecularColor *= saturate( specularStrength );
	LightingTerms_t light = InitLightingTerms();
	ComputeDirectLighting( light, surface );
	CalculateIndirectLighting( light, surface );
	float3 ao = screenAo ? CalculateDiffuseAmbientOcclusion( surface, light ) : surface.flAmbientOcclusion.xxx;
	light.vDiffuse.rgb *= diffuse * lerp( 1.0.xxx, ao, surface.flAmbientOcclusionDirectDiffuse );
	light.vIndirectDiffuse.rgb *= ambient * ao;
	float3 specAO = screenAo ? CalculateSpecularAmbientOcclusion( surface, light ) : surface.flAmbientOcclusion.xxx;
	float3 color = surface.vDiffuseColor.rgb * (light.vDiffuse.rgb + light.vIndirectDiffuse.rgb)
		+ light.vSpecular.rgb * lerp( 1.0.xxx, specAO, surface.flAmbientOcclusionDirectSpecular )
		+ light.vIndirectSpecular.rgb * specAO + surface.vEmissive.rgb;
	if ( DepthNormals::WantsDepthNormals() ) return DepthNormals::Output( m.Normal, m.Roughness, m.Opacity );
	if ( g_bWireframeMode ) return g_vWireframeColor;
	if ( ToolsVis::WantsToolsVis() )
	{
		float4 debugColor = float4( color, m.Opacity );
		return ShadingModelStandard::DoToolsVis( debugColor, m, light );
	}
	if ( g_bFogEnabled ) color = Fog::Apply( m.WorldPosition, m.ScreenPosition.xy, color );
	color = isfinite( color ) ? clamp( color, 0.0, 12.0 ) : 0.0;
	return float4( color, m.Opacity );
}
