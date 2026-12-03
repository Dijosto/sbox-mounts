using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

internal static class EmitterColor
{
	public static void Apply( ParticleEffect effect, UnrealParticleEmitter layer )
	{
		if ( !layer.UseColorScale || layer.Colors is not { Length: > 0 } keys ) return;
		var gradient = new Gradient();
		foreach ( var key in keys )
		{
			uint c = key.Bgra;
			gradient.AddColor( key.Time, new Color32( (byte)(c >> 16), (byte)(c >> 8), (byte)c ) );
			// Brighten and translucent emitters commonly author RGB keys with a zero alpha byte.
			if ( layer.DrawStyle is 1 or 4 ) gradient.AddAlpha( key.Time, (c >> 24) / 255f );
		}
		effect.ApplyColor = true;
		effect.Gradient = new() { Type = ParticleGradient.ValueType.Gradient, GradientA = gradient };
	}
}
