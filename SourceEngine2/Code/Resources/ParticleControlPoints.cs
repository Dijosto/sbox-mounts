using Sandbox;

namespace SourceEngine2;

/// <summary>Inputs supplied to a mounted effect instance and its children before activation.</summary>
[Hide]
public sealed class ParticleControlPoints : Component
{
	public record struct Point( int Index, Model Model, Vector3 Value, string SnapshotPath )
	{
		public Rotation? Orientation { get; init; }
	}

	[Property] public Point[] Points { get; set; } = [];

	internal static Vector3 Value( ParticleControlPoints inputs, int index, Vector3 origin ) =>
		inputs?.Find( index )?.Value ?? (index == 0 ? origin : Vector3.Zero);

	internal static Rotation Axes( ParticleControlPoints inputs, int index, Rotation emitterRotation ) =>
		inputs?.Find( index )?.Orientation ?? (index == 0 ? emitterRotation : Rotation.Identity);

	internal Point? Find( int index )
	{
		if ( index < 0 ) return null;
		foreach ( var point in Points )
			if ( point.Index == index ) return point;
		return null;
	}
}
