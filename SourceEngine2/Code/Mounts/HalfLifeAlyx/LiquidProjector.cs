using Sandbox;
using SourceEngine2;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HalfLifeAlyx;

[Hide]
public sealed class LiquidProjector : ParticleController
{
	internal const string Surface = "shaders/hlvr/liquid_projector.shader";
	[Property] public Material Material { get; set; }

	Model box;
	readonly List<SceneObject> volumes = [];

	internal static Action<GameObject> Read( Dictionary<string, object> renderer )
	{
		if ( renderer.GetValueOrDefault( "m_hProjectedMaterial" ) is not string path
			|| renderer.GetValueOrDefault( "m_bProjectWater" ) is not false
			|| renderer.Keys.Any( key => key is not ("_class" or "m_hProjectedMaterial" or "m_bProjectWater") ) ) return null;
		var material = Material.Load( $"mount://hlalyx/{path}" );
		if ( material?.ShaderName != Surface ) return null;
		return go => go.AddComponent<LiquidProjector>().Material = material;
	}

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
				volumes.Add( volume );
			}
			var draw = volumes[count++];
			var rotation = Rotation.FromYaw( p.Angles.roll );
			var size = new Vector3( p.Size.x, p.Size.y, p.Size.x );
			var scale = size / box.Bounds.Size;
			draw.Transform = new Transform( p.Position - rotation * (box.Bounds.Center * scale), rotation, scale );
			draw.Attributes.Set( "ProjectionCenter", p.Position );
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
