using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

internal static class ParticlePrefab
{
	public static PrefabFile Create( string ident, string path, Dictionary<string, object> root )
	{
		if ( root?.GetValueOrDefault( "_class" ) as string != "CParticleSystemDefinition" ) return null;

		var renderers = Operators( root, "m_Renderers" );
		var children = root.GetValueOrDefault( "m_Children" ) as object[] ?? [];
		float initial = Number( root, "m_nInitialParticles", 0 );
		int groupId = Convert.ToInt32( root.GetValueOrDefault( "m_nGroupID" ) );
		(int Group, int Count)? selection = null;
		var preEmission = Operators( root, "m_PreEmissionOperators" );
		if ( preEmission is [Dictionary<string, object> choose] && choose.GetValueOrDefault( "_class" ) is "C_OP_ChooseRandomChildrenInGroup" )
		{
			if ( choose.GetValueOrDefault( "m_bRunOnce" ) is not true
				|| choose.Keys.Any( k => k is not ("_class" or "m_bRunOnce" or "m_nChildGroupID" or "m_flNumberOfChildren") )
				|| !ParticleLiteral.Scalar( choose.GetValueOrDefault( "m_flNumberOfChildren" ) ?? 1, out var count )
				|| count < 0 || count >= int.MaxValue || count != MathF.Truncate( count ) ) return null;
			selection = (Convert.ToInt32( choose.GetValueOrDefault( "m_nChildGroupID" ) ?? 1 ), (int)count);
		}
		if ( initial == 0 && renderers.Length == 0 && children.Length > 0 && Operators( root, "m_Emitters" ).Length == 0
			&& Operators( root, "m_Initializers" ).Length == 0 && Operators( root, "m_Operators" ).Length == 0
			&& (preEmission.Length == 0 || selection.HasValue) && Operators( root, "m_ForceGenerators" ).Length == 0
			&& Operators( root, "m_Constraints" ).Length == 0 )
			return Build( ident, path, children, groupId, selection, null );

		string texture = null;
		Action<GameObject> configureRenderer = null;
		Dictionary<string, object> modelRenderer = null;
		bool additive = false;
		float brightness = 1;
		float spriteScale = 1;
		float? refraction = null;
		Vector3? spriteNormal = null;
		Color spriteTint = Color.White;
		bool layered = false;
		bool trail = false;
		float layerZoom = 1, layerRate = 1;
		int secondMin = 0, secondMax = 0;
		float spriteAlpha = 1, centerY = 0, feather = 0;
		RangedFloat sizeFade = default, distanceFade = default;
		Vector2 distanceAlpha = default;
		float? animationRate = null;
		bool fitToLife = false, manualSheet = false;
		ParticleFloat? manualFrame = null;
		bool snapToFrame = false;
		if ( ident == "cs2" && renderers.FirstOrDefault() is Dictionary<string, object> firstRenderer
			&& firstRenderer.GetValueOrDefault( "m_bOnlyRenderInEffectsWaterPass" ) is true )
		{
			foreach ( var item in renderers )
			{
				if ( item is not Dictionary<string, object> renderer || !CounterStrike2.WaterFoamSprite.TryConfigure( renderer, out var configure ) ) return null;
				configureRenderer += configure;
			}
		}
		else if ( renderers is [Dictionary<string, object> projected] && projected.GetValueOrDefault( "_class" ) is "C_OP_RenderProjected" )
		{
			configureRenderer = ident switch
			{
				"cs2" => CounterStrike2.ProjectedParticle.Read( projected ),
				"hlalyx" => HalfLifeAlyx.LiquidProjector.Read( projected ),
				"dota2" => Dota2.GroundProjection.Read( projected ),
				_ => null
			};
			if ( configureRenderer is null ) return null;
		}
		else if ( renderers is [Dictionary<string, object> light] && light.GetValueOrDefault( "_class" ) is "C_OP_RenderStandardLight" )
		{
			configureRenderer = ParticlePointLight.Read( light );
			if ( configureRenderer is null ) return null;
		}
		else if ( renderers is [Dictionary<string, object> model] && model.GetValueOrDefault( "_class" ) is "C_OP_RenderModels" )
		{
			modelRenderer = model;
		}
		else if ( renderers.Length > 0 )
		{
			if ( renderers is not [Dictionary<string, object> renderer] || renderer.GetValueOrDefault( "_class" ) is not ("C_OP_RenderSprites" or "C_OP_RenderTrails")
				|| renderer.GetValueOrDefault( "m_bOnlyRenderInEffectsWaterPass" ) is true ) return null;
			trail = renderer.GetValueOrDefault( "_class" ) is "C_OP_RenderTrails";
			if ( renderer.GetValueOrDefault( "m_bRefract" ) is true )
			{
				if ( ident != "cs2" || renderer.GetValueOrDefault( "m_nOrientationType" ) is not (null or "PARTICLE_ORIENTATION_SCREEN_ALIGNED")
					|| renderer.GetValueOrDefault( "m_nOutputBlendMode" ) is not (null or "PARTICLE_OUTPUT_BLEND_MODE_ALPHA")
					|| renderer.GetValueOrDefault( "m_bAdditive" ) is true || renderer.GetValueOrDefault( "m_bDisableZBuffering" ) is true
					|| renderer.GetValueOrDefault( "m_nFeatheringMode" ) is not "PARTICLE_DEPTH_FEATHERING_ON_OPTIONAL"
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flRefractAmount" ), out var strength )
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flFeatheringMaxDist" ), out feather )
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flCenterYOffset" ) ?? 0, out centerY )
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAlphaScale" ) ?? 1, out spriteAlpha ) ) return null;
				refraction = strength;
			}
			if ( renderer.ContainsKey( "m_flStartFadeSize" ) || renderer.ContainsKey( "m_flEndFadeSize" ) )
			{
				if ( !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flStartFadeSize" ) ?? 1e8f, out var start )
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flEndFadeSize" ) ?? 2e8f, out var end )
					|| !float.IsFinite( start ) || !float.IsFinite( end ) || start < 0 || end <= start ) return null;
				sizeFade = new( start, end );
			}
			if ( trail )
			{
				// VelocityStretch places V=1 at the head, matching a Source trail with its V axis flipped.
				if ( renderer.Keys.Any( key => key is not ("_class" or "m_vecTexturesInput") )
					|| renderer.GetValueOrDefault( "m_vecTexturesInput" ) is not object[] { Length: 1 } layers
					|| layers[0] is not Dictionary<string, object> layer || layer.Count != 2
					|| layer.GetValueOrDefault( "m_hTexture" ) is not string pathToTexture
					|| layer.GetValueOrDefault( "m_TextureControls" ) is not Dictionary<string, object> controls || controls.Count != 1
					|| !ParticleLiteral.Scalar( controls.GetValueOrDefault( "m_flFinalTextureScaleV" ), out var vScale ) || vScale != -1 ) return null;
				texture = pathToTexture;
			}
			else if ( SpriteTexture( renderer ) is { } spritePath ) texture = spritePath;
			else if ( refraction is null && renderer.GetValueOrDefault( "m_vecTexturesInput" ) is object[] { Length: 2 } layers
				&& layers[0] is Dictionary<string, object> alphaLayer && layers[1] is Dictionary<string, object> rgbLayer
				&& alphaLayer.Count == 2 && alphaLayer.GetValueOrDefault( "m_nTextureChannels" ) is "SPRITECARD_TEXTURE_CHANNEL_MIX_A"
				&& alphaLayer.GetValueOrDefault( "m_hTexture" ) is string sheet && Equals( rgbLayer.GetValueOrDefault( "m_hTexture" ), sheet )
				&& rgbLayer.Count == 3 && rgbLayer.GetValueOrDefault( "m_nTextureChannels" ) is "SPRITECARD_TEXTURE_CHANNEL_MIX_RGB"
				&& rgbLayer.GetValueOrDefault( "m_TextureControls" ) is Dictionary<string, object> controls
				&& controls.Keys.All( k => k is "m_flZoomScale" or "m_flFinalTextureUVRotation" )
				&& ParticleLiteral.Scalar( controls.GetValueOrDefault( "m_flZoomScale" ) ?? 1, out layerZoom )
				&& ParticleLiteral.Scalar( controls.GetValueOrDefault( "m_flFinalTextureUVRotation" ) ?? 0, out layerRate ) )
			{
				texture = sheet;
				layered = true;
				if ( renderer.GetValueOrDefault( "m_nFeatheringMode" ) is "PARTICLE_DEPTH_FEATHERING_ON_OPTIONAL"
					&& !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flFeatheringMaxDist" ) ?? 15, out feather ) ) return null;
			}
			else return null;
			if ( !trail && !layered && refraction is null && renderer.GetValueOrDefault( "m_nOrientationType" )
				is 3 or 3L or "3" or "PARTICLE_ORIENTATION_ALIGN_TO_PARTICLE_NORMAL" )
			{
				var normal = Vector3.Up;
				if ( root.TryGetValue( "m_ConstantNormal", out var value ) && !ParticleLiteral.Vector( value, out normal ) ) return null;
				if ( renderer.GetValueOrDefault( "m_nColorBlendType" ) is not (null or "PARTICLE_COLOR_BLEND_MULTIPLY")
					|| !ParticleLiteral.ColorScale( renderer, out spriteTint ) ) return null;
				spriteNormal = normal;
			}
			if ( !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flOverbrightFactor" ) ?? 1, out brightness ) ) return null;
			if ( !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flRadiusScale" ) ?? 1, out spriteScale ) ) return null;
			var animation = renderer.GetValueOrDefault( "m_nAnimationType" );
			if ( animation is "ANIMATION_TYPE_MANUAL_FRAMES" )
			{
				if ( layered || trail || refraction.HasValue || renderer.GetValueOrDefault( "m_bAnimateInFPS" ) is true
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAlphaScale" ) ?? 1, out spriteAlpha ) || !float.IsFinite( spriteAlpha )
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAnimationRate" ) ?? 1, out var manualRate ) || manualRate != 1 ) return null;
				manualSheet = true;
				snapToFrame = renderer.GetValueOrDefault( "m_bBlendFramesSeq0" ) is false;
				if ( renderer.GetValueOrDefault( "m_nFeatheringMode" ) is "PARTICLE_DEPTH_FEATHERING_ON_OPTIONAL"
					&& !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flFeatheringMaxDist" ) ?? 15, out feather ) ) return null;
			}
			else if ( animation is "ANIMATION_TYPE_FIT_LIFETIME" || (animation is null or "ANIMATION_TYPE_FIXED_RATE"
				&& renderer.GetValueOrDefault( "m_bAnimateInFPS" ) is not true) )
			{
				if ( renderer.GetValueOrDefault( "m_bAnimateInFPS" ) is true
					|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAnimationRate" ) ?? 0.1f, out var rate )
					|| !float.IsFinite( rate ) || rate < 0 ) return null;
				animationRate = rate;
				fitToLife = animation is "ANIMATION_TYPE_FIT_LIFETIME" && Number( root, "m_nBehaviorVersion", 0 ) >= 10;
				snapToFrame = renderer.GetValueOrDefault( "m_bBlendFramesSeq0" ) is false;
			}
			switch ( renderer.GetValueOrDefault( "m_nOutputBlendMode" ) )
			{
				case "PARTICLE_OUTPUT_BLEND_MODE_ADD": additive = true; break;
				case "PARTICLE_OUTPUT_BLEND_MODE_ALPHA": break;
				case null: additive = renderer.GetValueOrDefault( "m_bAdditive" ) is true; break;
				default: return null;
			}
		}

		if ( manualSheet ) spriteTint = spriteTint.WithAlphaMultiplied( spriteAlpha );
		if ( !trail && !layered && !additive && refraction is null && texture is not null && renderers is [Dictionary<string, object> cardRenderer]
			&& cardRenderer.GetValueOrDefault( "m_nOrientationType" ) is null or "PARTICLE_ORIENTATION_SCREEN_ALIGNED"
			&& ParticleLiteral.Scalar( cardRenderer.GetValueOrDefault( "m_flDiffuseAmount" ), out var diffuse ) && diffuse == 0
			&& ParticleLiteral.Scalar( cardRenderer.GetValueOrDefault( "m_flSelfIllumAmount" ), out var selfIllum ) && selfIllum == 1
			&& cardRenderer.GetValueOrDefault( "VisibilityInputs" ) is Dictionary<string, object> visibility
			&& LayeredParticleSprite.ReadDistanceFade( visibility, out var range, out distanceAlpha ) )
		{
			distanceFade = range;
			if ( cardRenderer.GetValueOrDefault( "m_nFeatheringMode" ) is "PARTICLE_DEPTH_FEATHERING_ON_OPTIONAL"
				&& !ParticleLiteral.Scalar( cardRenderer.GetValueOrDefault( "m_flFeatheringMaxDist" ) ?? 15, out feather ) ) return null;
		}

		var emitters = Operators( root, "m_Emitters" );
		float openingBurst = 0;
		Dictionary<string, object> emitter;
		switch ( emitters )
		{
			case [] when initial > 0:
				emitter = null;
				break;
			case [Dictionary<string, object> single]:
				emitter = single;
				break;
			case [Dictionary<string, object> burst, Dictionary<string, object> continuous]
				when burst.GetValueOrDefault( "_class" ) is "C_OP_InstantaneousEmitter"
				&& continuous.GetValueOrDefault( "_class" ) is "C_OP_ContinuousEmitter":
				if ( burst.Keys.Any( key => key is not ("_class" or "m_nParticlesToEmit") )
					|| !ParticleLiteral.Scalar( burst.GetValueOrDefault( "m_nParticlesToEmit" ) ?? 100, out openingBurst )
					|| !float.IsFinite( openingBurst ) || openingBurst < 0 ) return null;
				emitter = continuous;
				break;
			default: return null;
		}
		bool instantaneous = emitter is null || emitter.GetValueOrDefault( "_class" ) as string == "C_OP_InstantaneousEmitter";
		if ( !instantaneous && emitter.GetValueOrDefault( "_class" ) as string != "C_OP_ContinuousEmitter" ) return null;
		string amountField = instantaneous ? "m_nParticlesToEmit" : "m_flEmitRate";
		if ( instantaneous && emitter is not null && emitter.Keys.Any( key => key != "_class" && key != amountField && key is not ("m_nMinParticlesToEmit" or "m_nSnapshotControlPoint" or "m_flStartTime") ) ) return null;
		if ( !ParticleLiteral.Scalar( emitter?.GetValueOrDefault( "m_flStartTime" ) ?? 0, out float emissionStart )
			|| !float.IsFinite( emissionStart ) || emissionStart < 0 ) return null;
		// An opening burst belongs at collection start even when the rate emitter starts later.
		if ( emissionStart > 0 && (initial > 0 || openingBurst > 0) ) return null;
		float emissionDuration = 0;
		if ( !instantaneous && (!ParticleLiteral.Scalar( emitter.GetValueOrDefault( "m_flEmissionDuration" ) ?? 0, out emissionDuration )
			|| !float.IsFinite( emissionDuration ) || emissionDuration < 0) ) return null;
		var amount = emitter is null ? 0 : emitter.GetValueOrDefault( amountField );
		Vector4? tiers = null;
		float emission;
		if ( amount is Dictionary<string, object> input && input.GetValueOrDefault( "m_nType" ) is "PF_TYPE_PARTICLE_DETAIL_LEVEL" )
		{
			if ( input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT") ) return null;
			var values = new Vector4( Number( input, "m_flLOD0", 0 ), Number( input, "m_flLOD1", 0 ),
				Number( input, "m_flLOD2", 0 ), Number( input, "m_flLOD3", 0 ) );
			emission = values.x;
			if ( values != new Vector4( emission, emission, emission, emission ) ) tiers = values;
		}
		else if ( !ParticleLiteral.Scalar( amount ?? 100, out emission ) ) return null;
		if ( instantaneous && emitter?.GetValueOrDefault( "m_nMinParticlesToEmit" ) is { } minimum
			&& (tiers.HasValue || !ParticleLiteral.Scalar( minimum, out var minBurst ) || minBurst != emission) ) return null;

		bool decay = false;
		bool spin = false;
		float yawSpeed = 0;
		bool move = false;
		Action<GameObject> positionNoise = null;
		float drag = 0;
		float maxSpeed = -1;
		Vector3 gravity = default;
		ParticleFloat? radiusScale = null;
		Curve? alphaScale = null;
		ParticleAlphaCurve.ControlPointInput? initialAlpha = null;
		Vector4? speedRange = null, spinRange = null, secondaryOpacity = null;
		float speedBlend = 1, opacityBlend = 1;
		Curve? speedOpacity = null;
		Func<GameObject, ParticleSimpleFade> alphaNoise = null;
		float? simpleFade = null, simpleFadeIn = null;
		bool simpleFadeInLast = false;
		Vector2 alphaLimits = default;
		Dictionary<string, object> fadeIn = null, fadeOut = null;
		bool fadeInLast = false, normalizeNormal = false;
		Vector4? normalBlend = null;
		Func<GameObject, ParticleNormalRotation> rotateNormal = null;
		foreach ( var op in Operators( root, "m_Operators" ) )
		{
			if ( op is not Dictionary<string, object> entry ) return null;
			if ( speedOpacity.HasValue && entry.GetValueOrDefault( "_class" ) is ("C_OP_FadeIn" or "C_OP_FadeOut" or "C_OP_FadeInSimple" or "C_OP_FadeOutSimple") ) return null;
			switch ( entry.GetValueOrDefault( "_class" ) )
			{
				case "C_OP_RotateVector" when move && rotateNormal is null && normalBlend is null && !normalizeNormal:
					rotateNormal = ParticleNormalRotation.Read( entry );
					if ( rotateNormal is null ) return null;
					break;
				case "C_OP_LerpToOtherAttribute" when rotateNormal is null && normalBlend is null && !normalizeNormal:
					if ( !ParticleNormalBlend.Read( entry, out var interpolation ) ) return null;
					normalBlend = interpolation;
					break;
				case "C_OP_NormalizeVector" when !normalizeNormal && entry.Count == 2 && Number( entry, "m_nFieldOutput", 6 ) == 21:
					normalizeNormal = true;
					break;
				case "C_OP_Decay": decay = true; break;
				case "C_OP_SetFloat" when modelRenderer?.GetValueOrDefault( "m_bManualAnimFrame" ) is true && !manualFrame.HasValue && Number( entry, "m_nOutputField", 3 ) == 38:
					if ( !ReadReplacement( entry, out var frameScale, out var blend ) || blend != 1
						|| frameScale.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_AGE_NORMALIZED"
						|| frameScale.GetValueOrDefault( "m_nMapType" ) is not "PF_MAP_TYPE_MULT"
						|| !ParticleLiteral.Scalar( frameScale.GetValueOrDefault( "m_flMultFactor" ) ?? 1, out var factorFrames ) || !float.IsFinite( factorFrames ) ) return null;
					manualFrame = new ParticleFloat( 0, factorFrames ) { Evaluation = ParticleFloat.EvaluationType.Life };
					break;
				case "C_OP_SetFloat" when manualSheet && !manualFrame.HasValue && Number( entry, "m_nOutputField", 3 ) == 38:
					if ( !ReadReplacement( entry, out var frameInput, out var frameBlend ) || frameBlend != 1
						|| !ParticleLiteral.RemappedScalar( frameInput, null, out var frame ) ) return null;
					frame.Evaluation = ParticleFloat.EvaluationType.Life;
					manualFrame = frame;
					break;
				case "C_OP_SetFloat" when !move && secondaryOpacity is null && Number( entry, "m_nOutputField", 3 ) == 16
					&& (renderers.Length == 0 || renderers is [Dictionary<string, object> projection] && projection.GetValueOrDefault( "_class" ) is "C_OP_RenderProjected"):
					if ( !TrySpeedRange( entry, out secondaryOpacity, out var secondaryBlend ) || secondaryBlend != 1 ) return null;
					break;
				case "C_OP_SetFloat" when move && speedRange is null && Number( entry, "m_nOutputField", 3 ) == 26:
					if ( !TrySpeedRange( entry, out speedRange, out speedBlend ) ) return null;
					break;
				case "C_OP_SetFloat" when speedRange.HasValue && speedOpacity is null && alphaScale is null && alphaNoise is null
					&& Number( entry, "m_nOutputField", 3 ) == 7 && entry.GetValueOrDefault( "m_InputValue" ) is Dictionary<string, object> scratch
					&& scratch.GetValueOrDefault( "m_nType" ) is "PF_TYPE_PARTICLE_FLOAT" && Number( scratch, "m_nScalarAttribute", 3 ) == 26:
					if ( !ReadReplacement( entry, out _, out opacityBlend )
						|| !ParticleAlphaCurve.TryRead( scratch, out var opacity, out alphaLimits ) ) return null;
					speedOpacity = opacity;
					break;
				case "C_OP_SetFloat" when simpleFadeIn is null && simpleFade is null && alphaScale is null && alphaNoise is null && fadeIn is null && fadeOut is null:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_nOutputField" or "m_nSetMethod" or "m_InputValue") )
						|| Number( entry, "m_nOutputField", 0 ) != 7
						|| entry.GetValueOrDefault( "m_nSetMethod" ) is not "PARTICLE_SET_SCALE_INITIAL_VALUE"
						|| entry.GetValueOrDefault( "m_InputValue" ) is not Dictionary<string, object> alphaInput ) return null;
					if ( speedOpacity.HasValue ) return null;
					if ( alphaInput.GetValueOrDefault( "m_nType" ) is "PF_TYPE_PARTICLE_AGE_NORMALIZED" && ParticleAlphaCurve.TryRead( alphaInput, out var curve, out alphaLimits ) ) alphaScale = curve;
					else if ( positionNoise is not null || (alphaNoise = ParticleAlphaNoise.Read( alphaInput )) is null ) return null;
					break;
				case "C_OP_FadeIn" when simpleFadeIn is null && fadeIn is null && alphaScale is null && alphaNoise is null:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_flFadeInTimeMin" or "m_flFadeInTimeMax" or "m_bProportional") ) ) return null;
					fadeIn = entry;
					fadeInLast = fadeOut is not null;
					break;
				case "C_OP_FadeInSimple" when simpleFadeIn is null && fadeIn is null && alphaScale is null:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_flFadeInTime" or "m_nFieldOutput") )
						|| Number( entry, "m_nFieldOutput", 7 ) != 7 ) return null;
					simpleFadeIn = Number( entry, "m_flFadeInTime", 0.25f );
					if ( !float.IsFinite( simpleFadeIn.Value ) ) return null;
					simpleFadeInLast = simpleFade is not null || fadeOut is not null;
					break;
				case "C_OP_FadeOutSimple" when simpleFade is null && fadeIn is null && fadeOut is null && alphaScale is null:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_flFadeOutTime" or "m_nFieldOutput") )
						|| Number( entry, "m_nFieldOutput", 7 ) != 7 ) return null;
					simpleFade = Number( entry, "m_flFadeOutTime", 0.25f );
					if ( !float.IsFinite( simpleFade.Value ) ) return null;
					break;
				case "C_OP_FadeOut" when simpleFade is null && fadeOut is null && alphaScale is null && alphaNoise is null:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_flFadeOutTimeMin" or "m_flFadeOutTimeMax" or "m_bEaseInAndOut" or "m_bProportional" or "m_flFadeBias") )
						|| !(Number( entry, "m_flFadeBias", 0.5f ) is >= 0 and < 1) ) return null;
					fadeOut = entry;
					break;
				case "C_OP_BasicMovement" when !move:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_Gravity" or "m_fDrag" or "m_nMaxConstraintPasses") ) ) return null;
					if ( entry.TryGetValue( "m_Gravity", out var force ) && !ParticleLiteral.Vector( force, out gravity ) ) return null;
					if ( entry.TryGetValue( "m_fDrag", out var loss ) && !ParticleLiteral.Scalar( loss, out drag ) ) return null;
					move = true;
					break;
				case "C_OP_SpinYaw" when entry.Keys.All( key => key is "_class" or "m_nSpinRateDegrees" ):
					yawSpeed += Number( entry, "m_nSpinRateDegrees", 0 );
					break;
				case "C_OP_RemapSpeed" when move && spin && spinRange is null && Number( entry, "m_nFieldOutput", 0 ) == 5:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_nFieldOutput" or "m_flInputMin" or "m_flInputMax"
						or "m_flOutputMin" or "m_flOutputMax" or "m_nSetMethod" or "m_bScaleInitialRange") ) ) return null;
					if ( entry.GetValueOrDefault( "m_nSetMethod" ) is { } method ? !Equals( method, "PARTICLE_SET_SCALE_INITIAL_VALUE" )
						: entry.GetValueOrDefault( "m_bScaleInitialRange" ) is not true ) return null;
					if ( !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flInputMin" ) ?? 0, out var inputSpeedMin )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flInputMax" ) ?? 1, out var inputSpeedMax )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flOutputMin" ) ?? 0, out var spinMin )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flOutputMax" ) ?? 1, out var spinMax ) ) return null;
					spinRange = new( inputSpeedMin, inputSpeedMax, spinMin, spinMax );
					break;
				case "C_OP_SpinUpdate" when entry.Count == 1 && !spin: spin = true; break;
				case "C_OP_VectorNoise" when positionNoise is null:
					positionNoise = ParticlePositionNoise.Read( entry );
					if ( positionNoise is null ) return null;
					break;
				case "C_OP_MaxVelocity" when move && maxSpeed < 0:
					if ( entry.Keys.Any( k => k is not ("_class" or "m_flMaxVelocity") )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flMaxVelocity" ) ?? 0, out maxSpeed )
						|| !float.IsFinite( maxSpeed ) || maxSpeed < 0 ) return null;
					break;
				case "C_OP_InterpolateRadius" when radiusScale is null:
					if ( !ParticleRadius.TryRead( entry, out var scale ) ) return null;
					radiusScale = scale;
					break;
				default: return null;
			}
		}
		if ( move && positionNoise is not null ) return null;
		Vector3 frequency = default, noiseScale = default;
		float radialPull = 0, twistAmount = 0;
		Vector3 twistAxis = default;
		bool localTwist = false;
		int accelerationCP = -1;
		Vector3 accelerationScale = Vector3.One;
		Action<GameObject> impulseReceiver = null, impulseSource = null;
		bool hasForce = false;
		foreach ( var item in Operators( root, "m_ForceGenerators" ) )
		{
			if ( !move || item is not Dictionary<string, object> force ) return null;
			if ( force.GetValueOrDefault( "_class" ) is "C_OP_ExternalGameImpulseForce" )
			{
				if ( impulseReceiver is not null || (impulseReceiver = ParticleImpulseReceiver.Read( force )) is null ) return null;
				continue;
			}
			if ( hasForce ) return null;
			hasForce = true;
			bool supported = force.GetValueOrDefault( "_class" ) switch
			{
				"C_OP_AttractToControlPoint" => ParticleForces.ReadRadialPull( force, out radialPull ),
				"C_OP_LocalAccelerationForce" => ParticleForces.ReadAcceleration( force, out accelerationCP, out accelerationScale ),
				"C_OP_CurlNoiseForce" => ParticleForces.ReadNoise( force, out frequency, out noiseScale ),
				"C_OP_TwistAroundAxis" => ParticleForces.ReadTwist( force, out twistAxis, out twistAmount, out localTwist ),
				_ => false
			};
			if ( !supported ) return null;
		}
		Action<GameObject> configureContact = null;
		var constraints = Operators( root, "m_Constraints" );
		if ( constraints.Length != 0 )
		{
			if ( !move || constraints is not [Dictionary<string, object> constraint] ) return null;
			configureContact = ParticleWorldContact.Read( constraint );
			if ( configureContact is null ) return null;
		}
		float? stopTime = null;
		bool destroyOnStop = false;
		if ( preEmission.Length > 0 && selection is null )
		{
			if ( preEmission is not [Dictionary<string, object> stop] || stop.GetValueOrDefault( "_class" ) is not "C_OP_StopAfterCPDuration"
				|| stop.Keys.Any( k => k is not ("_class" or "m_flDuration" or "m_bDestroyImmediately" or "m_bPlayEndCap") )
				|| !ParticleLiteral.Scalar( stop.GetValueOrDefault( "m_flDuration" ) ?? 1, out var timeLimit )
				|| !float.IsFinite( timeLimit ) ) return null;
			stopTime = timeLimit;
			destroyOnStop = stop.GetValueOrDefault( "m_bDestroyImmediately" ) is true;
		}

		var constantColor = root.GetValueOrDefault( "m_ConstantColor" ) as Array;
		if ( !ParticleLiteral.Color24( constantColor, out var baseColor ) ) return null;
		// Alpha is a separate particle field. An alpha initializer replaces the system default.
		ParticleFloat alpha = constantColor is { Length: 4 } ? Convert.ToSingle( constantColor.GetValue( 3 ) ) / 255 : 1;
		ParticleGradient? randomColor = null;
		Action<GameObject> controlPointColor = null;
		float tintAmount = 0;
		var tintMode = ParticleLightTint.BlendMode.Replace;
		ParticleFloat diameter = 2 * Number( root, "m_flConstantRadius", 1 );
		ParticleFloat lifetime = Number( root, "m_flConstantLifespan", 1 );
		ParticleFloat? roll = null, rollRemap = null;
		int rollCP = -1, rollAxis = 0;
		float rollOffset = 0;
		ParticleFloat? yaw = null;
		(int Min, int Max)? sequence = null;
		ParticleSequence.Choice[] sequenceChoices = null;
		ParticleFloat rollSpeed = 0;
		int velocityCP = 0;
		ParticleSphere sphere = null;
		ParticleRingWave.Definition ring = null;
		ParticleVector3? positionOffset = null, normalOffset = null, initialNormal = null;
		Vector3? scratchVector = null;
		ParticleFloat? scratchFloat = null;
		int normalCP = 0;
		bool localNormal = false, normalize = false;
		var defaultNormal = Vector3.Up;
		Func<GameObject, ParticleGroundPlacement> placeOnGround = null;
		bool localOffset = false;
		int offsetCP = 0;
		int inputVelocityCP = -1, inheritVelocityCP = -1;
		float inheritVelocityScale = 1;
		float inputVelocityScale = 1;
		(Vector3 Min, Vector3 Max)? localVelocity = null;
		(Vector3 Min, Vector3 Max, float Space, float Time)? velocityNoise = null;
		float speedMin = 0, speedMax = 0;
		List<ParticleSnapshotInitializer.Binding> snapshotFields = null;
		float snapshotRadiusScale = 1;
		foreach ( var op in Operators( root, "m_Initializers" ) )
		{
			if ( op is not Dictionary<string, object> entry ) return null;
			switch ( entry.GetValueOrDefault( "_class" ) )
			{
				case "C_INIT_CreateParticleImpulse" when impulseSource is null:
					impulseSource = ParticleImpulseSource.Read( entry );
					if ( impulseSource is null ) return null;
					break;
				case "C_INIT_InitFromCPSnapshot":
					if ( !ParticleSnapshotInitializer.Read( entry,
						(int)Number( root, "m_nSnapshotControlPoint", 0 ), out var binding ) ) return null;
					snapshotFields ??= [];
					snapshotFields.RemoveAll( b => b.Field == binding.Field );
					snapshotFields.Add( binding );
					if ( binding.Field == ParticleSnapshotInitializer.Field.Roll ) rollCP = -1;
					if ( binding.Field == ParticleSnapshotInitializer.Field.Color && controlPointColor is not null ) return null;
					if ( binding.Field == ParticleSnapshotInitializer.Field.Radius ) snapshotRadiusScale = 1;
					break;
				case "C_INIT_InitFloat" when entry.GetValueOrDefault( "m_nSetMethod" ) is "PARTICLE_SET_SCALE_INITIAL_VALUE"
					&& Number( entry, "m_nOutputField", 3 ) == 3 && snapshotFields?.Any( b => b.Field == ParticleSnapshotInitializer.Field.Radius ) == true:
					if ( entry.Keys.Any( key => key is not ("_class" or "m_InputValue" or "m_nOutputField" or "m_nSetMethod") )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_InputValue" ), out var factor ) || !float.IsFinite( factor ) ) return null;
					snapshotRadiusScale *= factor;
					break;
				case "C_INIT_RandomLifeTime" when entry.Keys.All( key => key is "_class" or "m_fLifetimeMin" or "m_fLifetimeMax" or "m_fLifetimeRandExponent" ):
					float minLife = Number( entry, "m_fLifetimeMin", 0 );
					float maxLife = Number( entry, "m_fLifetimeMax", 0 );
					float exponent = Number( entry, "m_fLifetimeRandExponent", 1 );
					if ( minLife == maxLife ) lifetime = minLife;
					else if ( exponent == 1 ) lifetime = new ParticleFloat( minLife, maxLife );
					else if ( exponent is 2 or 3 )
					{
						// A single cubic Hermite segment exactly represents either power.
						float slope = exponent * (maxLife - minLife);
						lifetime = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed,
							CurveA = new Curve( new Curve.Frame( 0, minLife ), new Curve.Frame( 1, maxLife, -slope, slope ) ) };
					}
					else return null;
					break;
				case "C_INIT_InitFloat" when entry.Keys.All( key => key is "_class" or "m_InputValue" or "m_nOutputField" ):
					int field = Convert.ToInt32( entry.GetValueOrDefault( "m_nOutputField" ) ?? 3 );
					snapshotFields?.RemoveAll( b => (int)b.Field == field );
					if ( entry.GetValueOrDefault( "m_InputValue" ) is not Dictionary<string, object> scalar ) return null;
					if ( field == 7 && scalar.GetValueOrDefault( "m_nType" ) is "PF_TYPE_CONTROL_POINT_COMPONENT" )
					{
						int cp = Convert.ToInt32( scalar.GetValueOrDefault( "m_nControlPoint" ) );
						int axis = Convert.ToInt32( scalar.GetValueOrDefault( "m_nVectorComponent" ) );
						if ( !alphaScale.HasValue || cp < 0 || axis is < 0 or > 2 || !ParticleAlphaCurve.TryRead( scalar, out var initialCurve, out var limits ) ) return null;
						initialAlpha = new( cp, axis, initialCurve, limits );
						break;
					}
					if ( field == 4 && rollCP >= 0 && scalar.GetValueOrDefault( "m_nType" ) is "PF_TYPE_PARTICLE_FLOAT" )
					{
						if ( rollRemap.HasValue || !ParticleLiteral.RemappedScalar( scalar, 4, out var remap ) ) return null;
						rollRemap = remap;
						break;
					}
					if ( !TryScalar( scalar, field == 3 ? 2 : 1, out var value ) ) return null;
					switch ( field )
					{
						case 1: lifetime = value; break;
						case 3: diameter = value; break;
						case 4: rollCP = -1; roll = value; break;
						case 5: rollSpeed = value; break;
						case 7: initialAlpha = null; alpha = value; break;
						case 18: scratchFloat = value; break;
						default: return null;
					}
					break;
				case "C_INIT_RemapInitialCPDirectionToRotation" when Number( entry, "m_nFieldOutput", 0 ) == 4:
					if ( entry.Keys.Any( k => k is not ("_class" or "m_nFieldOutput" or "m_nCP" or "m_nAxis" or "m_flOffsetRot") )
						|| !int.TryParse( (entry.GetValueOrDefault( "m_nCP" ) ?? 0).ToString(), out rollCP ) || rollCP < 0
						|| !int.TryParse( (entry.GetValueOrDefault( "m_nAxis" ) ?? 0).ToString(), out rollAxis ) || rollAxis is < 0 or > 2
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flOffsetRot" ) ?? 0, out rollOffset ) || !float.IsFinite( rollOffset ) ) return null;
					roll = 0;
					rollRemap = null;
					break;
				case "C_INIT_RandomRotation" when Number( entry, "m_nFieldOutput", 4 ) is 4 or 12
					&& Number( entry, "m_flRotationRandExponent", 1 ) == 1 && entry.GetValueOrDefault( "m_bRandomlyFlipDirection" ) is not true
					&& entry.Keys.All( key => key is "_class" or "m_nFieldOutput" or "m_flRotationRandExponent" or "m_bRandomlyFlipDirection"
						or "m_flDegrees" or "m_flDegreesMin" or "m_flDegreesMax" ):
					float offsetDegrees = Number( entry, "m_flDegrees", 0 );
					int angleField = (int)Number( entry, "m_nFieldOutput", 4 );
					snapshotFields?.RemoveAll( b => (int)b.Field == angleField );
					float minDegrees = offsetDegrees + Number( entry, "m_flDegreesMin", 0 );
					float maxDegrees = offsetDegrees + Number( entry, "m_flDegreesMax", 360 );
					if ( !float.IsFinite( minDegrees ) || !float.IsFinite( maxDegrees ) || minDegrees > maxDegrees ) return null;
					ParticleFloat rotation = minDegrees == maxDegrees ? (ParticleFloat)minDegrees : new ParticleFloat( minDegrees, maxDegrees );
					if ( angleField == 12 ) yaw = rotation;
					else { rollCP = -1; roll = rotation; }
					break;
				case "C_INIT_RandomScalar" when Number( entry, "m_nFieldOutput", 3 ) == 5
					&& entry.Keys.All( key => key is "_class" or "m_nFieldOutput" or "m_flMin" or "m_flMax" ):
					float lowSpin = Number( entry, "m_flMin", 0 ).RadianToDegree();
					float highSpin = Number( entry, "m_flMax", 0 ).RadianToDegree();
					if ( !float.IsFinite( lowSpin ) || !float.IsFinite( highSpin ) || lowSpin > highSpin ) return null;
					rollSpeed = new ParticleFloat( lowSpin, highSpin );
					break;
				case "C_INIT_RandomAlpha":
					initialAlpha = null;
					alpha = new( Number( entry, "m_nAlphaMin", 0 ) / 255, Number( entry, "m_nAlphaMax", 255 ) / 255 );
					break;
				case "C_INIT_InitVec" when Number( entry, "m_nOutputField", 6 ) == 6 && tintAmount == 0
					&& entry.Keys.All( k => k is "_class" or "m_InputValue" or "m_nOutputField" )
					&& entry.GetValueOrDefault( "m_InputValue" ) is Dictionary<string, object> colorInput:
					controlPointColor = ParticleControlPointColor.Read( colorInput );
					if ( controlPointColor is null ) return null;
					randomColor = null;
					snapshotFields?.RemoveAll( b => b.Field == ParticleSnapshotInitializer.Field.Color );
					break;
				case "C_INIT_ColorLitPerParticle" when randomColor is null:
				case "C_INIT_RandomColor" when randomColor is null:
					snapshotFields?.RemoveAll( b => b.Field == ParticleSnapshotInitializer.Field.Color );
					controlPointColor = null;
					tintAmount = Number( entry, "m_flTintPerc", 0 );
					if ( !float.IsFinite( tintAmount ) || tintAmount is < 0 or > 1 ) return null;
					if ( entry["_class"] is "C_INIT_ColorLitPerParticle" )
					{
						// At zero tint the per-particle light sample and its amplification have no contribution.
						if ( tintAmount != 0 || entry.Keys.Any( k => k is not ("_class" or "m_ColorMin" or "m_ColorMax" or "m_flTintPerc"
							or "m_nTintBlendMode" or "m_TintMin" or "m_TintMax" or "m_flLightAmplification") ) ) return null;
					}
					else if ( entry.Keys.Any( k => k is not ("_class" or "m_ColorMin" or "m_ColorMax" or "m_flTintPerc" or "m_nTintBlendMode" or "m_nFieldOutput") )
						|| Number( entry, "m_nFieldOutput", 6 ) != 6 ) return null;
					if ( tintAmount > 0 && !ParticleLightTint.TryReadMode( entry.GetValueOrDefault( "m_nTintBlendMode" ), out tintMode ) ) return null;
					if ( !ParticleLiteral.Color24( entry.GetValueOrDefault( "m_ColorMin" ), out var low )
						|| !ParticleLiteral.Color24( entry.GetValueOrDefault( "m_ColorMax" ), out var high ) ) return null;
					randomColor = low == high ? low : new ParticleGradient { Type = ParticleGradient.ValueType.Range,
						Evaluation = ParticleGradient.EvaluationType.Particle, ConstantA = low, ConstantB = high };
					break;
				case "C_INIT_RandomSecondSequence" when (layered || trail) && entry.Keys.All( key => key is "_class" or "m_nSequenceMin" or "m_nSequenceMax" ):
					secondMin = Convert.ToInt32( entry.GetValueOrDefault( "m_nSequenceMin" ) );
					secondMax = Convert.ToInt32( entry.GetValueOrDefault( "m_nSequenceMax" ) );
					if ( secondMin < 0 || secondMax < secondMin || secondMax > 255 ) return null;
					break;
				case "C_INIT_RandomSequence" when sequence is null && entry.Keys.All( key => key is "_class" or "m_nSequenceMin" or "m_nSequenceMax" or "m_WeightedList" ):
					int first = Convert.ToInt32( entry.GetValueOrDefault( "m_nSequenceMin" ) );
					int last = Convert.ToInt32( entry.GetValueOrDefault( "m_nSequenceMax" ) );
					if ( first < 0 || last < first || last > 255 ) return null;
					if ( !ParticleSequence.TryReadWeights( entry.GetValueOrDefault( "m_WeightedList" ), out sequenceChoices ) ) return null;
					sequence = (first, last);
					break;
				case "C_INIT_RandomYawFlip" when yaw is null && entry.Keys.All( key => key is "_class" or "m_flPercent" ):
					float chance = Number( entry, "m_flPercent", 0.5f );
					yaw = chance <= 0 ? 0f : chance >= 1 ? 180f : new ParticleFloat
					{
						Type = ParticleFloat.ValueType.Curve,
						Evaluation = ParticleFloat.EvaluationType.Seed,
						CurveA = new Curve( new Curve.Frame( 0, 180 ) { Mode = Curve.HandleMode.Stepped }, new Curve.Frame( chance, 0 ) )
					};
					break;
				case "C_INIT_RandomRadius" when entry.Keys.All( key => key is "_class" or "m_flRadiusMin" or "m_flRadiusMax" ):
					snapshotFields?.RemoveAll( b => b.Field == ParticleSnapshotInitializer.Field.Radius );
					diameter = new( 2 * Number( entry, "m_flRadiusMin", 1 ), 2 * Number( entry, "m_flRadiusMax", 1 ) );
					break;
				case "C_INIT_CreateWithinSphere" when entry.Count == 1:
				case "C_INIT_CreateWithinBox" when entry.Keys.All( key => key is "_class" or "m_bLocalSpace" ):
				case "C_INIT_PositionOffset" when entry.Count == 1:
					break;
				case "C_INIT_PositionPlaceOnGround" when placeOnGround is null:
					placeOnGround = ParticleGroundPlacement.Read( entry );
					if ( placeOnGround is null ) return null;
					break;
				case "C_INIT_RandomVector" when normalOffset is null && Number( entry, "m_nFieldOutput", 6 ) == 21:
					if ( entry.Keys.Any( k => k is not ("_class" or "m_nFieldOutput" or "m_vecMin" or "m_vecMax") )
						|| !ParticleLiteral.Vector( entry.GetValueOrDefault( "m_vecMin" ), out var lowNormal )
						|| !ParticleLiteral.Vector( entry.GetValueOrDefault( "m_vecMax" ), out var highNormal ) ) return null;
					initialNormal = new ParticleVector3 { X = new( lowNormal.x, highNormal.x ), Y = new( lowNormal.y, highNormal.y ), Z = new( lowNormal.z, highNormal.z ) };
					break;
				case "C_INIT_InitVec" when Number( entry, "m_nOutputField", 6 ) == 22:
					if ( entry.Keys.Any( k => k is not ("_class" or "m_nOutputField" or "m_InputValue") )
						|| !ParticleLiteral.Vector( entry.GetValueOrDefault( "m_InputValue" ), out var targetNormal ) ) return null;
					scratchVector = targetNormal;
					break;
				case "C_INIT_NormalOffset" when normalOffset is null:
					if ( !ParticlePositionOffset.TryRead( entry, out var offsetNormal, out localNormal, out normalCP, normal: true )
						|| root.TryGetValue( "m_ConstantNormal", out var constantNormal ) && !ParticleLiteral.Vector( constantNormal, out defaultNormal ) ) return null;
					normalOffset = offsetNormal;
					normalize = entry.GetValueOrDefault( "m_bNormalize" ) is true;
					break;
				case "C_INIT_PositionOffset" when positionOffset is null && placeOnGround is null:
					if ( !ParticlePositionOffset.TryRead( entry, out var offset, out localOffset, out offsetCP ) ) return null;
					positionOffset = offset;
					break;
				case "C_INIT_RingWave" when sphere is null && ring is null && positionOffset is null && placeOnGround is null:
					ring = ParticleRingWave.Definition.Read( entry );
					if ( ring is null ) return null;
					break;
				case "C_INIT_CreateWithinSphere" or "C_INIT_CreateWithinSphereTransform" when sphere is null && ring is null && placeOnGround is null:
					sphere = ParticleSphere.Read( entry );
					if ( sphere is null ) return null;
					break;
				case "C_INIT_InitialVelocityNoise" when velocityNoise is null:
					if ( entry.Keys.Any( k => k is not ("_class" or "m_vecOutputMin" or "m_vecOutputMax" or "m_flNoiseScaleLoc" or "m_flNoiseScale") ) ) return null;
					var lowVelocity = Vector3.Zero;
					var highVelocity = Vector3.One;
					if ( entry.TryGetValue( "m_vecOutputMin", out var lowInput ) && !ParticleLiteral.Vector( lowInput, out lowVelocity )
						|| entry.TryGetValue( "m_vecOutputMax", out var highInput ) && !ParticleLiteral.Vector( highInput, out highVelocity )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flNoiseScaleLoc" ) ?? 0.01f, out var space )
						|| !ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_flNoiseScale" ) ?? 1f, out var time ) ) return null;
					velocityNoise = (lowVelocity, highVelocity, space, time);
					break;
				case "C_INIT_InheritVelocity" when inheritVelocityCP < 0:
					if ( !ParticleControlPointVelocity.Read( entry, "m_nControlPointNumber", out inheritVelocityCP, out inheritVelocityScale ) ) return null;
					break;
				case "C_INIT_VelocityFromCP" when inputVelocityCP < 0:
					if ( !ParticleControlPointVelocity.Read( entry, "m_nControlPoint", out inputVelocityCP, out inputVelocityScale ) ) return null;
					break;
				case "C_INIT_VelocityRandom" when localVelocity is null:
					velocityCP = (int)Number( entry, "m_nControlPointNumber", 0 );
					Vector3 min = default, max = default;
					foreach ( var (key, parameter) in entry )
					{
						if ( key is "_class" or "m_nControlPointNumber" ) continue;
						if ( key == "m_fSpeedMin" && ParticleLiteral.Scalar( parameter, out speedMin ) && float.IsFinite( speedMin ) ) continue;
						if ( key == "m_fSpeedMax" && ParticleLiteral.Scalar( parameter, out speedMax ) && float.IsFinite( speedMax ) ) continue;
						if ( key == "m_LocalCoordinateSystemSpeedMin" && ParticleLiteral.Vector( parameter, out min ) ) continue;
						if ( key == "m_LocalCoordinateSystemSpeedMax" && ParticleLiteral.Vector( parameter, out max ) ) continue;
						return null;
					}
					localVelocity = (min, max);
					break;
				default:
					return null;
			}
		}

		string snapshotPath = null;
		bool snapshotColor = false;
		bool scheduledBurst = false;
		int burstCP = instantaneous && emitter is not null ? (int)Number( emitter, "m_nSnapshotControlPoint", -1 ) : -1;
		if ( burstCP >= 0 || snapshotFields is { Count: > 0 } )
		{
			if ( root.GetValueOrDefault( "m_hSnapshot" ) is string snapshot )
			{
				var parent = MountUtility.FindLoader( path )?.Parent;
				var local = parent is null ? null : MountUtility.FindLoader( $"{parent.Path}/{snapshot}" );
				snapshotPath = local?.Path ?? $"mount://{ident}/{snapshot}";
			}
			var hasColor = snapshotFields?.Any( b => b.Field == ParticleSnapshotInitializer.Field.Color ) == true;
			var rows = hasColor || burstCP >= 0 ? ParticleSnapshotInitializer.Load( snapshotPath ) : null;
			if ( hasColor )
			{
				snapshotColor = rows is not null && !rows.GetVectors( "color" ).IsEmpty;
				if ( (snapshotColor || snapshotPath is null) && tintAmount > 0 ) return null;
			}
			if ( burstCP >= 0 )
			{
				if ( burstCP != (int)Number( root, "m_nSnapshotControlPoint", 0 ) || tiers.HasValue
					|| (rows is null && snapshotPath is not null) ) return null;
				scheduledBurst = rows is null || !rows.GetScalars( "creation_time" ).IsEmpty;
				if ( sphere is null && ring is null && initial == 0 ) scheduledBurst = true;
				else if ( scheduledBurst ) return null;
				emission = rows?.Count ?? 0;
			}
		}
		Sprite sprite = null;
		if ( modelRenderer is not null )
		{
			var normal = Vector3.Up;
			if ( root.TryGetValue( "m_ConstantNormal", out var value ) && !ParticleLiteral.Vector( value, out normal ) ) return null;
			configureRenderer = ReadModelRenderer( ident, modelRenderer, normal, normalBlend.HasValue || rotateNormal is not null || initialNormal.HasValue || normalOffset.HasValue, manualFrame, snapshotFields?.Any( b => b.Field == ParticleSnapshotInitializer.Field.ScratchFloat ) == true );
			if ( configureRenderer is null ) return null;
		}
		if ( texture is not null && refraction is null && !layered )
		{
			sprite = GameResource.Load<Sprite>( $"mount://{ident}/{texture}/static.sprite" );
			if ( sprite is null ) return null;
			if ( trail && sprite.GetAnimation( 0 )?.Frames.FirstOrDefault()?.Texture?.SequenceCount > 0 ) return null;
			if ( sprite.GetAnimation( 0 )?.Frames.FirstOrDefault()?.Texture?.HasAnimatedSequences != true ) animationRate = null;
		}
		return Build( ident, path, children, groupId, selection, go =>
		{
			var effect = go.AddComponent<ParticleEffect>();
			if ( snapshotFields is { Count: > 0 } || scratchFloat.HasValue )
			{
				var initializer = go.AddComponent<ParticleSnapshotInitializer>();
				initializer.SnapshotControlPoint = (int)Number( root, "m_nSnapshotControlPoint", 0 );
				initializer.SnapshotPath = snapshotPath;
				initializer.ColorScale = spriteTint;
				initializer.Bindings = snapshotFields?.ToArray() ?? [];
				initializer.ScratchFloat = scratchFloat;
				initializer.RadiusScale = snapshotRadiusScale;
			}
			if ( initialNormal.HasValue || normalOffset.HasValue )
			{
				var modifier = go.AddComponent<ParticleNormalOffset>();
				modifier.Initial = initialNormal;
				modifier.Offset = normalOffset.GetValueOrDefault();
				modifier.ControlPoint = normalCP;
				modifier.LocalSpace = localNormal;
				modifier.DefaultNormal = defaultNormal;
				modifier.Normalize = normalize;
			}
			if ( normalBlend.HasValue || normalizeNormal && rotateNormal is null )
			{
				var blend = go.AddComponent<ParticleNormalBlend>();
				blend.Interpolation = normalBlend;
				blend.Target = scratchVector.GetValueOrDefault();
				blend.Normalize = normalizeNormal;
			}
			if ( stopTime is { } limit )
			{
				var stop = go.AddComponent<ParticleEmissionStop>();
				stop.Duration = limit;
				stop.DestroyParticles = destroyOnStop;
			}
			effect.MaxParticles = (int)Number( root, "m_nMaxParticles", 1000 );
			effect.Lifetime = decay ? lifetime : float.MaxValue;
			effect.ApplyRotation = yaw.HasValue || roll.HasValue || spin || yawSpeed != 0;
			effect.InitialYaw = yaw.GetValueOrDefault();
			effect.InitialRoll = roll.GetValueOrDefault();
			if ( rollCP >= 0 )
			{
				var orientation = go.AddComponent<ParticleControlPointRoll>();
				orientation.ControlPoint = rollCP;
				orientation.Axis = rollAxis;
				orientation.Offset = rollOffset;
				orientation.Remap = rollRemap;
			}
			var ringEmitter = ring?.Create( go, move, positionOffset, localOffset, offsetCP );
			ParticlePositionOffset placement = placeOnGround?.Invoke( go );
			if ( ring is null && positionOffset is { } offset )
			{
				placement ??= go.AddComponent<ParticlePositionOffset>();
				placement.Offset = offset;
				placement.LocalSpace = localOffset;
				placement.ControlPoint = offsetCP;
			}
			if ( move && (inputVelocityCP >= 0 || inheritVelocityCP >= 0) )
			{
				var input = go.AddComponent<ParticleControlPointVelocity>();
				input.ControlPoint = inputVelocityCP;
				input.Scale = inputVelocityScale;
				input.InheritControlPoint = inheritVelocityCP;
				input.InheritScale = inheritVelocityScale;
			}
			if ( move && localVelocity is { } velocity )
			{
				effect.StartVelocity = speedMin == speedMax ? speedMin : new ParticleFloat( speedMin, speedMax );
				ParticleLocalVelocity.Add( go, velocity.Min, velocity.Max, velocityCP );
			}
			if ( move && velocityNoise is { } noise )
			{
				var initializer = go.AddComponent<ParticleVelocityNoise>();
				initializer.Minimum = noise.Min;
				initializer.Maximum = noise.Max;
				initializer.SpatialFrequency = noise.Space;
				initializer.TemporalFrequency = noise.Time;
			}
			if ( manualSheet || animationRate.HasValue )
			{
				var rate = animationRate.GetValueOrDefault();
				effect.SheetSequence = true;
				effect.SnapToFrame = snapToFrame;
				effect.SequenceTime = manualSheet ? manualFrame.GetValueOrDefault() : fitToLife ? new ParticleFloat( 0, rate ) { Evaluation = ParticleFloat.EvaluationType.Life } : 0f;
				effect.SequenceSpeed = fitToLife || manualSheet ? 0f : rate;
				if ( sequence is { } ids ) effect.SequenceId = ParticleSequence.SeededId( ids.Min, ids.Max, sequenceChoices );
			}
			else if ( sequence is { } range )
			{
				var initializer = go.AddComponent<ParticleSequence>();
				initializer.Min = range.Min;
				initializer.Max = range.Max;
				initializer.Choices = sequenceChoices;
			}
			if ( spin || yawSpeed != 0 ) effect.AngularVelocity = new ParticleVector3 { Y = yawSpeed, Z = spin && spinRange is null ? rollSpeed : 0 };
			effect.ApplyShape = true;
			effect.ApplyColor = tintAmount == 0 && !snapshotColor && controlPointColor is null;
			controlPointColor?.Invoke( go );
			if ( tintAmount > 0 )
			{
				var tint = go.AddComponent<ParticleLightTint>();
				tint.Amount = tintAmount;
				tint.Mode = tintMode;
			}
			effect.ApplyAlpha = simpleFadeIn is null && simpleFade is null && fadeIn is null && fadeOut is null && alphaScale is null && alphaNoise is null && speedOpacity is null;
			if ( alphaNoise is not null || simpleFade.HasValue || (simpleFadeIn.HasValue && fadeOut is null) )
			{
				var fade = alphaNoise?.Invoke( go ) ?? go.AddComponent<ParticleSimpleFade>();
				fade.Duration = simpleFade.GetValueOrDefault();
				fade.FadeInDuration = simpleFadeIn.GetValueOrDefault();
				fade.FadeInLast = simpleFadeInLast;
			}
			if ( alphaScale is { } scale )
			{
				var controller = go.AddComponent<ParticleAlphaCurve>();
				controller.Scale = scale;
				controller.Limits = alphaLimits;
				controller.Initial = initialAlpha;
			}
			if ( fadeIn is not null || fadeOut is not null )
			{
				var controller = go.AddComponent<ParticleFade>();
				controller.FadeInLast = fadeInLast || simpleFadeInLast;
				if ( simpleFadeIn is { } duration )
				{
					controller.FadeIn = new( duration, duration );
					controller.ProportionalIn = true;
					controller.SimpleFadeIn = true;
				}
				if ( fadeIn is not null )
				{
					controller.FadeIn = new( Number( fadeIn, "m_flFadeInTimeMin", 0.25f ), Number( fadeIn, "m_flFadeInTimeMax", 0.25f ) );
					controller.ProportionalIn = fadeIn.GetValueOrDefault( "m_bProportional" ) is not false;
				}
				if ( fadeOut is not null )
				{
					controller.FadeOut = new( Number( fadeOut, "m_flFadeOutTimeMin", 0.25f ), Number( fadeOut, "m_flFadeOutTimeMax", 0.25f ) );
					controller.FadeBias = Number( fadeOut, "m_flFadeBias", 0.5f );
					controller.EaseOut = fadeOut.GetValueOrDefault( "m_bEaseInAndOut" ) is not false;
					controller.ProportionalOut = fadeOut.GetValueOrDefault( "m_bProportional" ) is not false;
				}
			}
			effect.Tint = (randomColor.HasValue || controlPointColor is not null ? Color.White : baseColor) * spriteTint;
			if ( randomColor.HasValue ) effect.Gradient = randomColor.Value;
			effect.Alpha = alpha;
			effect.Brightness = brightness;
			effect.InitialScale = diameter;
			bool applyForces = accelerationCP >= 0 || maxSpeed >= 0 || noiseScale != Vector3.Zero || radialPull != 0 || twistAmount != 0;
			effect.Force = !applyForces && gravity != Vector3.Zero;
			effect.ForceDirection = gravity;
			effect.ForceSpace = ParticleEffect.SimulationSpace.World;
			if ( applyForces )
			{
				var movement = go.AddComponent<ParticleForces>();
				movement.Gravity = gravity;
				movement.AccelerationControlPoint = accelerationCP;
				movement.AccelerationScale = accelerationScale;
				movement.RadialPull = radialPull;
				movement.TwistAxis = twistAxis;
				movement.TwistAmount = twistAmount;
				movement.LocalTwistAxis = localTwist;
				movement.Drag = Math.Clamp( drag, 0, 1 );
				movement.Frequency = frequency;
				movement.Scale = noiseScale;
				movement.MaximumSpeed = maxSpeed;
			}
			else if ( drag > 0 ) go.AddComponent<ParticleDrag>().Drag = Math.Min( drag, 1 );
			if ( radiusScale.HasValue ) effect.Scale = radiusScale.Value;
			ParticleEmitter source;
			if ( scheduledBurst )
			{
				var burst = go.AddComponent<ParticleSnapshotBurst>();
				burst.SnapshotControlPoint = burstCP;
				burst.SnapshotPath = snapshotPath;
				source = burst;
			}
			else source = (ParticleEmitter)ringEmitter ?? sphere?.Create( go, move ) ?? go.AddComponent<ParticleBoxEmitter>();
			if ( source is ParticleBoxEmitter box ) box.Size = Vector3.Zero;
			source.Loop = false;
			source.Delay = emissionStart;
			source.Duration = instantaneous || emissionDuration > 0 ? emissionDuration : float.MaxValue;
			source.Burst = initial + (instantaneous ? emission : openingBurst);
			source.Rate = instantaneous ? 0 : emission;
			if ( tiers is { } levels )
			{
				var detail = source.GameObject.AddComponent<ParticleEmissionDetail>();
				detail.IsBurst = instantaneous;
				detail.Amounts = instantaneous ? levels + new Vector4( initial, initial, initial, initial ) : levels;
			}
			positionNoise?.Invoke( go );
			if ( rotateNormal is not null ) rotateNormal( go ).Normalize |= normalizeNormal;
			configureContact?.Invoke( go );
			if ( speedRange.HasValue || spinRange.HasValue || secondaryOpacity.HasValue )
			{
				var speed = go.AddComponent<ParticleSpeedField>();
				speed.Range = speedRange;
				speed.SecondaryOpacity = secondaryOpacity;
				speed.SpinRange = spinRange;
				speed.InitialSpin = rollSpeed;
				speed.Blend = speedBlend;
				speed.Opacity = speedOpacity;
				speed.OpacityLimits = alphaLimits;
				speed.OpacityBlend = opacityBlend;
			}
			impulseReceiver?.Invoke( go );
			impulseSource?.Invoke( go );
			configureRenderer?.Invoke( go );
			if ( refraction is { } strength )
			{
				var card = go.AddComponent<RefractiveParticleSprite>();
				card.NormalSheet = $"mount://{ident}/{texture}";
				card.Strength = strength;
				card.AlphaScale = spriteAlpha;
				card.CenterY = centerY;
				card.FeatherDistance = feather;
				card.RadiusScale = spriteScale;
				return;
			}
			if ( layered || distanceFade.Max > 0 )
			{
				var card = go.AddComponent<LayeredParticleSprite>();
				card.TextureSheet = $"mount://{ident}/{texture}";
				card.SequenceMin = secondMin;
				card.SequenceMax = secondMax;
				card.LayerRate = layerRate == 0 ? 1 : layerRate;
				card.LayerZoom = Math.Max( 1, layerZoom );
				card.SizeFade = sizeFade;
				card.DistanceFade = distanceFade;
				card.DistanceAlpha = distanceAlpha;
				card.FeatherDistance = feather;
				card.RadiusScale = spriteScale;
				card.AlphaScale = 1;
				return;
			}
			if ( sprite is null ) return;
			var draw = go.AddComponent<ParticleSpriteRenderer>();
			if ( spriteNormal is { } normal )
			{
				draw.Alignment = ParticleSpriteRenderer.BillboardAlignment.Particle;
				go.AddComponent<ParticleSpriteNormal>().DefaultNormal = normal;
			}
			if ( manualSheet ) draw.DepthFeather = feather;
			draw.WrapSheetSequences = ident != "hlalyx";
			draw.Sprite = sprite;
			draw.VelocityStretch = trail;
			draw.Scale = spriteScale;
			draw.ApparentSizeFade = sizeFade;
			draw.Additive = additive;
		} );
	}

	[ThreadStatic] static HashSet<string> loadingParents;

	static PrefabFile Build( string ident, string path, object[] children, int groupId, (int Group, int Count)? selection, Action<GameObject> configure )
	{
		PrefabFile[] prefabs = [];
		int count = 0;
		if ( children.Length > 0 )
		{
			loadingParents ??= new( StringComparer.OrdinalIgnoreCase );
			if ( !loadingParents.Add( path ) ) return null;
			try
			{
				prefabs = new PrefabFile[children.Length];
				foreach ( var entry in children )
				{
					if ( entry is not Dictionary<string, object> child ) return null;
					if ( child.GetValueOrDefault( "m_bDisableChild" ) is true ) continue;
					if ( child.Keys.Any( key => key is not ("m_ChildRef" or "m_bDisableChild") )
						|| child.GetValueOrDefault( "m_bDisableChild" ) is not (null or false)
						|| child.GetValueOrDefault( "m_ChildRef" ) is not string reference ) return null;
					var childPath = $"mount://{ident}/{reference}.prefab";
					if ( loadingParents.Contains( childPath ) || PrefabFile.Load( childPath ) is not { } prefab ) return null;
					prefabs[count++] = prefab;
				}
			}
			finally
			{
				loadingParents.Remove( path );
			}
		}

		var builder = new PrefabBuilder().WithName( path );
		const string groupKey = "ParticleGroupId";
		if ( groupId != 0 ) builder.WithMetadata( groupKey, groupId.ToString() );
		var selectedGroup = selection?.Group.ToString();
		using ( builder.Scope() )
		{
			var root = new GameObject( false, path[(path.LastIndexOf( '/' ) + 1)..] );
			configure?.Invoke( root );
			List<PrefabFile> candidates = null;
			for ( int i = 0; i < count; i++ )
			{
				var prefab = prefabs[i];
				if ( selectedGroup is not null && prefab.GetMetadata( groupKey, "0" ) == selectedGroup )
					(candidates ??= []).Add( prefab );
				else
					GameObject.Clone( prefab, Transform.Zero, root );
			}
			if ( candidates is not null )
			{
				var picker = root.AddComponent<ParticleChildSelection>();
				picker.Candidates = candidates.ToArray();
				picker.Count = selection.Value.Count;
			}
			root.Enabled = true;
		}
		return builder.Create();
	}

	static bool TryScalar( Dictionary<string, object> input, float scale, out ParticleFloat value )
	{
		value = default;
		if ( input.GetValueOrDefault( "m_nMapType" ) is not (null or "PF_MAP_TYPE_DIRECT") ) return false;
		switch ( input.GetValueOrDefault( "m_nType" ) )
		{
			case "PF_TYPE_RANDOM_BIASED" when input.GetValueOrDefault( "m_nBiasType" ) is null or "PF_BIAS_TYPE_STANDARD"
				&& input.GetValueOrDefault( "m_nRandomMode" ) is null or "PF_RANDOM_MODE_CONSTANT"
				&& input.GetValueOrDefault( "m_bHasRandomSignFlip" ) is not true:
				float bias = (Number( input, "m_flBiasParameter", 0 ) + 1) * 0.5f;
				float low = scale * Number( input, "m_flRandomMin", 0 );
				float high = scale * Number( input, "m_flRandomMax", 1 );
				if ( !float.IsFinite( bias ) || high < low ) return false;
				if ( bias <= 0 || low == high ) value = low;
				else if ( bias >= 1 ) value = high;
				else if ( bias == 0.5f ) value = new ParticleFloat( low, high );
				else value = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed, CurveA = ParticleRadius.BiasedCurve( low, high, bias ) };
				return true;
			case "PF_TYPE_LITERAL":
				value = scale * Number( input, "m_flLiteralValue", 0 );
				return true;
			case "PF_TYPE_RANDOM_UNIFORM" when input.GetValueOrDefault( "m_nRandomMode" ) is null or "PF_RANDOM_MODE_CONSTANT":
				float min = scale * Number( input, "m_flRandomMin", 0 );
				float max = scale * Number( input, "m_flRandomMax", 1 );
				if ( input.GetValueOrDefault( "m_bHasRandomSignFlip" ) is not true )
					value = new( min, max );
				else if ( min == 0 )
					value = new( -max, max );
				else
				{
					// Each half of the seed range selects one sign and spans the authored magnitudes.
					value = new ParticleFloat
					{
						Type = ParticleFloat.ValueType.Curve,
						Evaluation = ParticleFloat.EvaluationType.Seed,
						CurveA = new Curve( Linear( 0, -max ), Linear( 0.5f, -min ), Linear( 0.5f, min ), Linear( 1, max ) )
					};
				}
				return true;
			default:
				return false;
		}
	}

	static Curve.Frame Linear( float time, float value ) => new( time, value ) { Mode = Curve.HandleMode.Linear };

	static string SpriteTexture( Dictionary<string, object> renderer )
	{
		if ( !renderer.TryGetValue( "m_vecTexturesInput", out var layers ) )
			return renderer.GetValueOrDefault( "m_hTexture" ) as string;

		if ( layers is not object[] inputs ) return null;
		string texture = null;
		foreach ( var input in inputs )
		{
			if ( input is not Dictionary<string, object> layer ) return null;
			if ( layer.GetValueOrDefault( "m_bEnabled" ) is false ) continue;
			if ( texture is not null || layer.GetValueOrDefault( "m_hTexture" ) is not string path
				|| layer.Keys.Any( key => key is not ("m_hTexture" or "m_nTextureBlendMode" or "m_bEnabled") )
				|| layer.GetValueOrDefault( "m_nTextureBlendMode" ) is not (null or "SPRITECARD_TEXTURE_BLEND_REPLACE") ) return null;
			texture = path;
		}
		return texture;
	}

	static Action<GameObject> ReadModelRenderer( string ident, Dictionary<string, object> renderer, Vector3 normal, bool useNormal, ParticleFloat? manualFrame, bool snapshotSubModel )
	{
		if ( renderer.Keys.Any( k => k is not ("_class" or "m_ModelList" or "m_hOverrideMaterial" or "m_flRadiusScale" or "m_bDisableShadows" or "m_MaterialVars" or "m_vecComponentScale" or "m_bIgnoreRadius" or "m_bIgnoreNormal" or "m_nModelCP" or "m_nSkinCP" or "m_vecColorScale" or "m_nColorBlendType" or "m_bAnimated" or "m_bOrientZ" or "m_flAnimationRate" or "m_bManualAnimFrame" or "m_nManualFrameField" or "m_bForceLoopingAnimation") )
			|| renderer.GetValueOrDefault( "m_bManualAnimFrame" ) is not (null or bool)
			|| renderer.GetValueOrDefault( "m_bForceLoopingAnimation" ) is not (null or bool)
			|| renderer.GetValueOrDefault( "m_nManualFrameField" ) is not (null or "38" or 38 or 38L)
			|| renderer.GetValueOrDefault( "m_bForceLoopingAnimation" ) is true && renderer.GetValueOrDefault( "m_bManualAnimFrame" ) is not true
			|| renderer.GetValueOrDefault( "m_bAnimated" ) is not (null or bool)
			|| renderer.GetValueOrDefault( "m_bOrientZ" ) is not (null or bool)
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flAnimationRate" ) ?? 30, out var animationRate )
			|| !float.IsFinite( animationRate ) || animationRate < 0
			|| renderer.GetValueOrDefault( "m_bIgnoreNormal" ) is not (null or true)
			|| renderer.GetValueOrDefault( "m_bIgnoreRadius" ) is not (null or bool)
			|| renderer.GetValueOrDefault( "m_nColorBlendType" ) is not (null or "PARTICLE_COLOR_BLEND_MULTIPLY")
			|| !ParticleLiteral.ColorScale( renderer, out var colorScale )
			|| !ParticleLiteral.Scalar( renderer.GetValueOrDefault( "m_flRadiusScale" ) ?? 1, out var scale ) ) return null;

		bool animated = renderer.GetValueOrDefault( "m_bAnimated" ) is true;
		bool orientZ = renderer.GetValueOrDefault( "m_bOrientZ" ) is true && renderer.GetValueOrDefault( "m_bIgnoreNormal" ) is not true;
		int modelCP = Convert.ToInt32( renderer.GetValueOrDefault( "m_nModelCP" ) ?? -1 );
		int skinCP = Convert.ToInt32( renderer.GetValueOrDefault( "m_nSkinCP" ) ?? -1 );
		bool ignoreRadius = renderer.GetValueOrDefault( "m_bIgnoreRadius" ) is true;
		ParticleModelAttributes.Binding[] bindings = [];
		ParticleVector3? componentScale = null;
		if ( renderer.TryGetValue( "m_vecComponentScale", out var axes ) )
		{
			if ( !ParticleModelAttributes.ReadScale( axes, out var parsed ) ) return null;
			componentScale = parsed;
		}
		if ( renderer.TryGetValue( "m_MaterialVars", out var input )
			&& (input is not object[] variables || (bindings = ParticleModelAttributes.Read( variables )) is null) ) return null;

		if ( renderer.GetValueOrDefault( "m_ModelList" ) is not (null or object[]) ) return null;
		var entries = (object[])renderer.GetValueOrDefault( "m_ModelList" ) ?? [];
		if ( modelCP < 0 && entries.Length == 0 ) return null;
		var choices = new List<ParticleModelRenderer.ModelEntry>( modelCP < 0 ? entries.Length : 0 );
		string[] fallback = modelCP >= 0 ? new string[entries.Length] : [];
		for ( int i = 0; i < entries.Length; i++ )
		{
			if ( entries[i] is not Dictionary<string, object> { Count: 1 } entry || entry.GetValueOrDefault( "m_model" ) is not string path ) return null;
			var mountedPath = $"mount://{ident}/{path}";
			if ( modelCP >= 0 ) fallback[i] = mountedPath;
			else
			{
				var model = Model.Load( mountedPath );
				if ( model is null || model.IsError || snapshotSubModel && model.Parts.Count != 1 ) return null;
				choices.Add( model );
			}
		}
		Material material = null;
		if ( renderer.GetValueOrDefault( "m_hOverrideMaterial" ) is string overridePath )
		{
			material = Material.Load( $"mount://{ident}/{overridePath}" );
			if ( material is null || material.IsError ) return null;
		}
		return go =>
		{
			ParticleModelRenderer draw;
			if ( animated || useNormal || orientZ || modelCP >= 0 || skinCP >= 0 || ignoreRadius || snapshotSubModel || bindings.Length > 0 || componentScale.HasValue || colorScale != Color.White )
			{
				ParticleModelAttributes bound;
				if ( animated )
				{
					var model = go.AddComponent<AnimatedParticleModel>();
					model.FramesPerSecond = animationRate;
					if ( renderer.GetValueOrDefault( "m_bManualAnimFrame" ) is true ) model.ManualFrame = manualFrame ?? (ParticleFloat)0;
					model.LoopFrames = renderer.GetValueOrDefault( "m_bForceLoopingAnimation" ) is true;
					bound = model;
				}
				else bound = go.AddComponent<ParticleModelAttributes>();
				bound.OrientZ = orientZ;
				bound.OrientForward = useNormal && !orientZ && renderer.GetValueOrDefault( "m_bIgnoreNormal" ) is not true;
				bound.DefaultNormal = normal;
				bound.FallbackModelPaths = fallback;
				bound.ModelControlPoint = modelCP;
				bound.SkinControlPoint = skinCP;
				bound.IgnoreRadius = ignoreRadius;
				bound.SnapshotSubModel = snapshotSubModel;
				bound.Bindings = bindings;
				bound.ColorScale = colorScale;
				bound.ComponentScale = componentScale;
				draw = bound;
			}
			else draw = go.AddComponent<ParticleModelRenderer>();
			draw.Choices = choices;
			draw.MaterialOverride = material;
			draw.Scale = scale * 0.5f; // ParticleEffect stores diameter, model scale uses radius.
			draw.CastShadows = renderer.GetValueOrDefault( "m_bDisableShadows" ) is not true;
		};
	}

	static bool TrySpeedRange( Dictionary<string, object> entry, out Vector4? range, out float blend )
	{
		range = null;
		if ( !ReadReplacement( entry, out var input, out blend )
			|| input.GetValueOrDefault( "m_nType" ) is not "PF_TYPE_PARTICLE_SPEED"
			|| input.GetValueOrDefault( "m_nMapType" ) is not "PF_MAP_TYPE_REMAP"
			|| input.GetValueOrDefault( "m_nInputMode" ) is not (null or "PF_INPUT_MODE_CLAMPED") ) return false;
		range = new( Number( input, "m_flInput0", 0 ), Number( input, "m_flInput1", 1 ),
			Number( input, "m_flOutput0", 0 ), Number( input, "m_flOutput1", 1 ) );
		return true;
	}

	static bool ReadReplacement( Dictionary<string, object> entry, out Dictionary<string, object> value, out float blend )
	{
		value = entry.GetValueOrDefault( "m_InputValue" ) as Dictionary<string, object>;
		blend = 1;
		return value is not null && entry.Keys.All( key => key is "_class" or "m_nOutputField" or "m_nSetMethod" or "m_InputValue" or "m_Lerp" )
			&& entry.GetValueOrDefault( "m_nSetMethod" ) is (null or "PARTICLE_SET_REPLACE_VALUE")
			&& ParticleLiteral.Scalar( entry.GetValueOrDefault( "m_Lerp" ) ?? 1, out blend );
	}

	static object[] Operators( Dictionary<string, object> root, string field )
	{
		if ( root.GetValueOrDefault( field ) is not object[] entries ) return [];
		static bool Enabled( object entry ) => entry is not Dictionary<string, object> op || op.GetValueOrDefault( "m_bDisableOperator" ) is not true;
		foreach ( var entry in entries )
			if ( !Enabled( entry ) ) return Array.FindAll( entries, Enabled );
		return entries;
	}
	static float Number( Dictionary<string, object> root, string field, float fallback ) => Convert.ToSingle( root.GetValueOrDefault( field ) ?? fallback );
}
