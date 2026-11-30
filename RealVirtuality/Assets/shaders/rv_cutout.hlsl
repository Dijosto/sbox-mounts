// A one-pixel contour for MSAA. Single-sample targets use the same silhouette.
float RvEdgeCoverage( float alpha, float cutoff )
{
	float width = max( fwidth( alpha ), 1.0 / 255.0 );
	float coverage = saturate( (alpha - cutoff) / width + 0.5 );
	clip( min( alpha - 0.5 / 255.0, coverage - (g_nMSAASampleCount > 1 ? 0.001 : 0.5) ) );
	return coverage;
}
