using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2;

[Hide]
public class ParticleProjection : ParticleController
{
	[Property] public Material Material { get; set; }
	/// <summary>Vertical offsets from the particle origin. A zero interval uses the particle width.</summary>
	[Property] public Vector2 DepthRange { get; set; }
	[Property] public bool FlipHorizontal { get; set; }

	Model box;
	readonly List<SceneObject> volumes = [];

	protected override void OnAfterStep( float delta )
	{
		int count = 0;
		foreach ( var p in ParticleEffect.Particles )
		{
			float alpha = p.Color.a * p.Alpha * ParticleSpeedField.Alpha2( p );
			if ( alpha < 1f / 255 || p.Size.x <= 0 || p.Size.y <= 0 ) continue;
			box ??= Model.Load( "models/dev/box.vmdl" );
			if ( count == volumes.Count )
			{
				var volume = new SceneObject( Scene.SceneWorld, box );
				volume.SetMaterialOverride( Material );
				volume.Flags.CastShadows = false;
				if ( FlipHorizontal ) volume.Attributes.Set( "FlipHorizontal", 1 );
				volumes.Add( volume );
			}
			var draw = volumes[count++];
			var rotation = Rotation.FromYaw( p.Angles.roll );
			var size = new Vector3( p.Size.x, p.Size.y, p.Size.x );
			var center = p.Position;
			if ( DepthRange.y > DepthRange.x )
			{
				center.z += (DepthRange.x + DepthRange.y) * 0.5f;
				size.z = DepthRange.y - DepthRange.x;
			}
			var scale = size / box.Bounds.Size;
			draw.Transform = new Transform( center - rotation * (box.Bounds.Center * scale), rotation, scale );
			draw.Attributes.Set( "ProjectionCenter", center );
			draw.Attributes.Set( "ProjectionSize", size );
			draw.Attributes.Set( "ProjectionAxis", rotation.Forward );
			draw.ColorTint = p.Color.WithAlpha( alpha );
		}
		while ( volumes.Count > count )
		{
			volumes[^1].Delete();
			volumes.RemoveAt( volumes.Count - 1 );
		}
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		foreach ( var volume in volumes ) volume.Delete();
		volumes.Clear();
	}
}
