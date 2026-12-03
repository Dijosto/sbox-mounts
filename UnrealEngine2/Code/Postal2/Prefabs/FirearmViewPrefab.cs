using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmViewPrefab( FirearmData data, string graph, string actionSound = null ) : Base.WeaponViewPrefab( data.ViewModel, graph, data.Skins )
{
	protected override BaseWeaponModel AddWeaponModel( SkinnedModelRenderer model )
	{
		var root = model.GameObject;
		if ( data.BeanBag is not null ) model.CreateBoneObjects = true;
		var view = data.BeanBag is null ? root.AddComponent<FirearmView>() : root.AddComponent<BeanBagView>();
		view.TracerEffect = data.UseBulletTracer ? GameObject.GetPrefab( $"mount://{Host.Ident}/{BulletTracerPrefab.AssetPath}" ) : null;
		view.ActionNotify = data.ActionNotify;
		if ( actionSound is not null ) view.ActionSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{actionSound}" );
		view.Bone = data.MuzzleBone;
		view.Offset = data.MuzzleOffset.WithY( -data.MuzzleOffset.y ) * Units.InchesPerUnit;
		var emitters = new List<ParticleEmitter>();
		view.PrimaryFlash = BuildFlash( data.Flashes[0] );
		view.AlternateFlash = BuildFlash( data.Flashes[1] );
		foreach ( var layer in data.AdditionalFlashes ) BuildFlash( layer );
		view.MuzzleEmitters = emitters.ToArray();
		return view;

		ParticleEffect BuildFlash( FirearmData.Flash flash )
		{
			if ( flash.Texture is null ) return null;
			var emitter = new GameObject( root, true, "Muzzle flash" ) { NetworkMode = NetworkMode.Never };
			var effect = emitter.AddComponent<ParticleEffect>();
			effect.MaxParticles = flash.Count;
			effect.Lifetime = new( flash.Life.x, flash.Life.y );
			effect.ApplyShape = true;
			effect.InitialScale = new( flash.Size.x * Units.InchesPerUnit, flash.Size.y * Units.InchesPerUnit );
			effect.Scale = flash.Scale.x == flash.Scale.y ? flash.Scale.x : new ParticleFloat
			{
				Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life,
				CurveA = new Curve( new Curve.Frame( 0, flash.Scale.x ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, flash.Scale.y ) )
			};
			effect.InitialRoll = new( flash.Spin.x * 360, flash.Spin.y * 360 );
			effect.ApplyRotation = flash.SpinRate != Vector2.Zero;
			effect.AngularVelocity = new() { Z = new( flash.SpinRate.x * 360, flash.SpinRate.y * 360 ) };
			var layer = flash.Source;
			effect.LocalSpace = layer is null || layer.CoordinateSystem == 1 ? 1 : 0;
			if ( layer is not null )
			{
				var min = layer.Velocity.Mins * Units.InchesPerUnit;
				var max = layer.Velocity.Maxs * Units.InchesPerUnit;
				effect.InitialVelocity = new() { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
				if ( layer.CoordinateSystem == 0 && layer.RotationSource == 1 && layer.Velocity != default )
					emitter.AddComponent<Base.EmitterVelocity>();
				Base.EmitterColor.Apply( effect, layer );
			}
			if ( layer is not null ) Base.ParticleEmitterPrefab.ApplySheet( effect, layer );
			if ( flash.Rate > 0 )
			{
				model.CreateAttachments = true;
				var socket = model.GetAttachmentObject( view.Bone );
				if ( socket is null && model.Model.Bones.GetBone( view.Bone ) is { } bone )
				{
					model.CreateBoneObjects = true;
					socket = model.GetBoneObject( bone );
				}
				if ( socket is null ) throw new System.InvalidOperationException( $"Missing muzzle {view.Bone} on {model.Model.ResourcePath}" );
				emitter.Parent = socket;
				emitter.LocalTransform = new Transform( view.Offset, data.MuzzleRotation );
				var bounds = layer?.Location ?? default;
				var source = Base.ParticleEmitterPrefab.AddEmitter( emitter, bounds.Size * Units.InchesPerUnit );
				emitter.LocalPosition += data.MuzzleRotation * bounds.Center * Units.InchesPerUnit;
				source.Enabled = false;
				if ( layer is not null ) source.Delay = new( layer.Delay.x, layer.Delay.y );
				source.Burst = 0;
				source.Rate = flash.Rate;
				source.Duration = flash.Count / flash.Rate;
				source.Loop = false;
				emitters.Add( source );
			}
			var sprite = emitter.AddComponent<ParticleSpriteRenderer>();
			sprite.Sprite = GameResource.Load<Sprite>( $"mount://{Host.Ident}/{flash.SpritePath}" );
			sprite.Additive = layer is null || layer.DrawStyle != 1;
			sprite.Lighting = false;
			sprite.RenderOptions.Game = false;
			sprite.RenderOptions.Overlay = true;
			return effect;
		}
	}
}
