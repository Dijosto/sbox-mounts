using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnrealEngine4.Base;
using UnrealEngine4.Formats;
using Quaternion = System.Numerics.Quaternion;

namespace UnrealEngine4.Spyro;

public sealed partial class SpyroMount
{
	// A hit from an enemy costs Spyro one of the four he can take.
	const float HitDamage = 25;

	/// <summary>
	/// Lists an NPC for every character blueprint that runs on the game's enemy states.
	/// </summary>
	internal override void AddGame( MountContext context, List<string> blueprints )
	{
		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( string blueprint in blueprints.OrderBy( b => b, StringComparer.OrdinalIgnoreCase ) )
		{
			// A character's blueprint is named for its number in the cast: BP_CES1009_Goon.
			string name = blueprint[(blueprint.LastIndexOf( '/' ) + 1)..];
			if ( !name.StartsWith( "BP_C" ) || name.Length < 12 || !char.IsDigit( name[6] ) || name[10] != '_' ) continue;
			UnrealPackage package;
			try
			{
				package = Content.Package( blueprint );
			}
			catch ( Exception )
			{
				continue;
			}
			if ( package is null || !package.Exports.Any( e => package.ClassName( e ) is "FalconEnemyComponent" or "FalconEnemyStateComponent" ) ) continue;

			string called = name[11..];
			string file = called.ToLowerInvariant();
			if ( !taken.Add( file ) ) taken.Add( file = name[3..].ToLowerInvariant() );
			var loader = new EnemyPrefab( blueprint, Spaced( called ) );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{file}.prefab", loader );
		}
	}

	/// <summary>
	/// A name run together, with spaces between its words.
	/// </summary>
	static string Spaced( string name )
	{
		var spaced = new System.Text.StringBuilder();
		for ( int i = 0; i < name.Length; i++ )
		{
			char letter = name[i] == '_' ? ' ' : name[i];
			if ( i > 0 && char.IsUpper( letter ) && (char.IsLower( name[i - 1] ) || char.IsDigit( name[i - 1] )) ) spaced.Append( ' ' );
			spaced.Append( letter );
		}
		return spaced.ToString();
	}

	sealed class EnemyPrefab( string blueprint, string title ) : ResourceLoader<SpyroMount>
	{
		PrefabFile prefab;

		protected override Task<object> LoadAsync()
		{
			var parts = Host.ClassComponents( blueprint, out var defaults );
			if ( Host.EnemyMesh( parts ) is not { } mesh ) return Task.FromResult<object>( null );
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
				.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Host.ResourceUri( mesh, "vmdl" ) );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, title );
				if ( Host.BuildEnemy( go, title, parts, defaults, 1 ) is null ) return Task.FromResult<object>( null );
			}
			return Task.FromResult<object>( prefab = builder.Create() );
		}

		protected override void Shutdown() => PrefabBuilder.Destroy( prefab );
	}

	string EnemyMesh( Dictionary<string, (string Class, UnrealProperties Properties)> parts )
	{
		if ( parts.TryGetValue( "CharacterMesh0", out var body ) && body.Properties.Object( "SkeletalMesh" ).Path is { } path ) return path;
		foreach ( var part in parts.Values )
			if ( part.Class == "SkeletalMeshComponent" && part.Properties.Object( "SkeletalMesh" ).Path is { } other ) return other;
		return null;
	}

	/// <summary>
	/// An enemy placed in a world stands there as an NPC, made from what its own components were left as; the rest
	/// of what makes up its actor is that NPC's, and is placed no other way.
	/// </summary>
	internal override bool PlaceActor( GameObject parent, UnrealLevel.Placed placed )
	{
		// A level begins where its start stands: an actor of the game's own, rooted at a capsule as a player's start is.
		if ( placed.Class == "CapsuleComponent" && placed.OwnerName?.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) == true )
		{
			if ( placed.Owner?.Object( "RootComponent" ).Name is not { } root || root == placed.Name ) PlaceSpawn( parent, placed, false );
			return true;
		}
		if ( PlaceLoot( parent, placed ) ) return true;
		if ( placed.Class == "FalconEnemyStateComponent" ) return true;
		var siblings = placed.Level.Siblings( placed );
		if ( !siblings.Exists( s => s.Class == "FalconEnemyComponent" ) ) return false;
		if ( placed.Class != "FalconEnemyComponent" ) return true;

		var parts = new Dictionary<string, (string Class, UnrealProperties Properties)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var sibling in siblings ) parts.TryAdd( sibling.Name, (sibling.Class, sibling.Properties) );
		var capsule = siblings.Find( s => s.Class == "CapsuleComponent" );
		if ( capsule is null || EnemyMesh( parts ) is null ) return true;

		string title = placed.OwnerClass is { Length: > 14 } type && type.StartsWith( "BP_C" ) ? Spaced( type[11..].Replace( "_C", "" ) ) : placed.OwnerClass ?? "Enemy";
		var rotation = capsule.Rotation;
		var go = new GameObject( true, title )
		{
			Parent = parent,
			WorldTransform = new Transform( ToEngine( capsule.Position ), ToEngine( new Vector4( rotation.X, rotation.Y, rotation.Z, rotation.W ) ) )
		};
		var enemy = BuildEnemy( go, title, parts, placed.Owner ?? new UnrealProperties(), capsule.Scale.z );
		if ( enemy is null )
		{
			go.Destroy();
			return true;
		}

		// It stands on its feet, where its capsule's middle was.
		go.WorldPosition -= Vector3.Up * capsule.Properties.Float( "CapsuleHalfHeight", 88 ) * capsule.Scale.z * Scale;

		// The path it walks is the one laid nearest it.
		if ( enemy.States.Exists( s => s.Movement is >= EnemyMovement.Waypoints and <= EnemyMovement.WaypointsReversedLooped ) )
		{
			float nearest = float.MaxValue;
			foreach ( var path in placed.Level.Components )
			{
				if ( path.Class != "SplineComponent" || path.OwnerClass != "PhasmidPatrolPath" ) continue;
				var points = new List<Vector3>();
				foreach ( var item in path.Properties.Struct( "SplineCurves" )?.Struct( "Position" )?.Array( "Points" ) ?? [] )
					if ( item is UnrealProperties point ) points.Add( ToEngine( path.Position + (Vector3)System.Numerics.Vector3.Transform( point.Vector( "OutVal" ) * path.Scale, path.Rotation ) ) );
				if ( points.Count == 0 ) continue;
				float away = points.Min( p => p.Distance( go.WorldPosition ) );
				if ( away >= nearest ) continue;
				nearest = away;
				enemy.Waypoints = points;
			}
		}
		Game.ActiveScene.NavMesh.IsEnabled = true;
		return true;
	}

	/// <summary>
	/// A gem, or whatever else is to be picked up: all its actor is made of goes under one object, which is gone
	/// when a player has walked into it.
	/// </summary>
	bool PlaceLoot( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Owner is not { } actor || !actor.Has( "LootValue" ) || !actor.Has( "LootCollectedSFX" ) ) return false;
		if ( actor.Object( "RootComponent" ).Name != placed.Name ) return true;

		var go = Stand( parent, placed );
		go.Name = Spaced( (placed.OwnerClass ?? "Loot").Replace( "BP_", "" ).Replace( "_C", "" ).Replace( "_", " " ) );
		go.IsStatic = false;
		go.WorldScale = 1;
		go.NetworkMode = NetworkMode.Object;
		float reach = 0;
		var middle = Vector3.Zero;
		foreach ( var part in placed.Level.Siblings( placed ) )
		{
			// The region it is taken in is its own to make; a decal under it and what marks its path in the editor are not drawn.
			if ( part.Class == "SphereComponent" )
			{
				if ( part.Name != "CollectionRegion" ) continue;
				reach = part.Properties.Float( "SphereRadius", 32 ) * MathF.Abs( part.Scale.z ) * Scale;
				middle = go.WorldTransform.PointToLocal( ToEngine( part.Position ) );
				continue;
			}
			PlaceComponent( go, part );
		}
		foreach ( var child in go.Children ) child.IsStatic = false;

		// It is walked through, not into.
		foreach ( var solid in go.GetComponentsInChildren<Collider>().ToList() ) solid.Destroy();

		var region = go.AddComponent<SphereCollider>();
		region.IsTrigger = true;
		region.Radius = reach > 0 ? reach : 24;
		region.Center = middle;
		var loot = go.AddComponent<Loot>();
		loot.Value = actor.Int( "LootValue", 1 );
		loot.CollectSound = SoundEventUri( actor.Object( "LootCollectedSFX" ).Path );
		loot.CollectEffect = actor.Object( "LootCollectedVFX" ).Path is { } effect ? ResourceUri( effect, "prefab" ) : null;
		return true;
	}

	/// <summary>
	/// Players start a level at its start. The other starts a hub has are where each of its portals lets a player
	/// back out, and are only somewhere to begin in a world with no start of its own.
	/// </summary>
	internal override void FinishLevel( GameObject root )
	{
		var spawns = root.GetComponentsInChildren<SpawnPoint>().ToList();
		if ( !spawns.Exists( s => s.GameObject.Name.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) ) ) return;
		foreach ( var spawn in spawns )
		{
			if ( !spawn.GameObject.Name.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) )
			{
				spawn.GameObject.Destroy();
				continue;
			}

			spawn.GameObject.GetOrAddComponent<LevelStart>();
		}
	}

	/// <summary>
	/// Makes an object an enemy: its body, its hull, what moves it, and the states that run it.
	/// </summary>
	Enemy BuildEnemy( GameObject go, string title, Dictionary<string, (string Class, UnrealProperties Properties)> parts, UnrealProperties defaults, float size )
	{
		string meshPath = EnemyMesh( parts );
		var model = meshPath is null ? null : Model.Load( ResourceUri( meshPath, "vmdl" ) );
		if ( model is null || model.IsError ) return null;
		var body = parts.Values.First( p => p.Class == "SkeletalMeshComponent" && p.Properties.Object( "SkeletalMesh" ).Path == meshPath ).Properties;
		var capsule = parts.Values.FirstOrDefault( p => p.Class == "CapsuleComponent" ).Properties ?? new UnrealProperties();
		if ( size == 1 ) size = capsule.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) ).z;
		float half = capsule.Float( "CapsuleHalfHeight", 88 ) * size * Scale, radius = MathF.Min( capsule.Float( "CapsuleRadius", 34 ) * size * Scale, half );

		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( "npc" );

		// The body hangs from the capsule's middle, turned and sized as the blueprint has it.
		var bodyTurn = UnrealLevel.ToQuaternion( body.Get<UnrealRotator>( "RelativeRotation" ) );
		var bodyPlace = body.Vector( "RelativeLocation" );
		var bodySize = body.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) );
		Vector3 Local( Vector3 unreal ) => ToEngine( unreal * size ) + Vector3.Up * half;
		var visual = new GameObject( go, true, "Model" )
		{
			LocalPosition = Local( bodyPlace ),
			LocalRotation = ToEngine( new Vector4( bodyTurn.X, bodyTurn.Y, bodyTurn.Z, bodyTurn.W ) ),
			LocalScale = bodySize * size
		};
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		Reskin( renderer, body.Array( "OverrideMaterials" ), true );

		var hull = new GameObject( go, true, "Collider" );
		hull.Tags.Add( "playercontroller" );
		var shape = hull.AddComponent<CapsuleCollider>();
		shape.Radius = radius;
		shape.Start = Vector3.Up * radius;
		shape.End = Vector3.Up * MathF.Max( half * 2 - radius, radius );
		var rigid = go.AddComponent<Rigidbody>();
		rigid.MotionEnabled = false;
		rigid.EnableImpactDamage = false;
		rigid.CollisionEventsEnabled = true;
		rigid.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var movement = parts.Values.FirstOrDefault( p => p.Class.EndsWith( "CharacterMovementComponent" ) ).Properties ?? new UnrealProperties();
		float speed = movement.Float( "MaxWalkSpeed", 600 ) * size * Scale;
		var agent = go.AddComponent<NavMeshAgent>();
		agent.Radius = radius;
		agent.Height = half * 2;
		agent.MaxSpeed = speed;
		agent.Acceleration = movement.Float( "MaxAcceleration", 2048 ) * size * Scale;
		var navigation = go.AddComponent<NavigationLayer>();
		// A body of its own on the ground: the routes laid over these hills run well under and over the ground itself.
		navigation.MovementMode = NavigationLayer.MovementModes.Physics;
		navigation.WalkSpeed = speed;
		navigation.RunSpeed = speed;
		go.AddComponent<SensesLayer>();
		var animation = go.AddComponent<AnimationLayer>();
		animation.EnableFootstepSounds = false;

		var enemy = go.AddComponent<Enemy>();
		enemy.DisplayName = title;
		enemy.Faction = "spyro_enemy";
		enemy.Renderer = renderer;
		enemy.Animation = animation;
		enemy.EyeHeight = half * 1.6f;
		enemy.Hull = hull;
		enemy.Speed = speed;
		enemy.TurnRate = movement.Get( "RotationRate", new UnrealRotator( 0, 360, 0 ) ).Yaw;

		var sequences = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < model.AnimationCount; i++ ) sequences[model.GetAnimationName( i )] = model.GetAnimationName( i );

		// With no animation of its own a state stands or runs: the two ends of the blueprint's blend between them.
		if ( Content.Find( defaults.Object( "LocomotionBlendspace" ).Path ?? "" ) is { } blend )
		{
			float least = float.MaxValue, most = float.MinValue;
			foreach ( var item in blend.Properties().Array( "SampleData" ) )
			{
				if ( item is not UnrealProperties sample || sample.Object( "Animation" ).Name is not { } name || !sequences.TryGetValue( name, out name ) ) continue;
				float at = sample.Vector( "SampleValue" ).x;
				if ( at < least ) (least, enemy.IdleSequence) = (at, name);
				if ( at > most ) (most, enemy.MoveSequence) = (at, name);
			}
		}
		enemy.IdleSequence ??= Plainest( sequences.Keys, "idle" );
		enemy.MoveSequence ??= Plainest( sequences.Keys, "run" ) ?? Plainest( sequences.Keys, "walk" ) ?? Plainest( sequences.Keys, "locomotion" ) ?? Plainest( sequences.Keys, "move" );

		// A place beside the body, as the body's own animations give it, in the enemy's terms.
		Vector3 Beside( Vector3 unreal ) => Local( bodyPlace + (Vector3)System.Numerics.Vector3.Transform( unreal * bodySize, bodyTurn ) );

		foreach ( var (key, part) in parts )
		{
			if ( part.Class == "FalconEnemyComponent" )
			{
				enemy.InitialState = part.Properties.String( "InitalStateName" );
				enemy.GlobalTriggers = Triggers( part.Properties.Array( "GlobalTriggers" ) );
				// Left at its great default an enemy has no count of hits: the first that hurts it is its last.
				int hits = part.Properties.Int( "HitPoints", 1 );
				enemy.MaxHealth = enemy.Health = hits is < 1 or > 1000 ? 1 : hits;
			}
			if ( part.Class != "FalconEnemyStateComponent" || part.Properties.Struct( "State" ) is not { } read ) continue;

			// A state left unnamed goes by its component's name: "State: LaunchToDeath", "FalconEnemyState_Flee".
			string stateName = read.String( "StateName" );
			if ( stateName is null or "" or "None" )
			{
				stateName = key;
				foreach ( string lead in new[] { "State: ", "FalconEnemyState_", "State_" } )
					if ( stateName.StartsWith( lead, StringComparison.OrdinalIgnoreCase ) ) stateName = stateName[lead.Length..];
			}
			if ( enemy.States.Exists( s => s.Name.Equals( stateName, StringComparison.OrdinalIgnoreCase ) ) ) continue;

			var state = new EnemyState
			{
				Name = stateName,
				DisableCollision = read.Bool( "bDisableCollision" ),
				DestroyOnExit = read.Bool( "bDestroySelfOnExit" ),
				WanderRadius = read.Float( "WanderOuterRadius", 300 ) * Scale,
				WanderDelay = read.Float( "WanderDelay", 1 ),
				Triggers = Triggers( read.Array( "Triggers" ) ),
				Movement = (read.String( "MovementMode" ) ?? "").Split( "::" )[^1] switch
				{
					"FacePlayer" => EnemyMovement.FacePlayer,
					"SeekPlayer" => EnemyMovement.SeekPlayer,
					"FleeFromPlayer" => EnemyMovement.FleeFromPlayer,
					"TraverseWaypointsOnce" => EnemyMovement.Waypoints,
					"TraverseWaypointsLooped" => EnemyMovement.WaypointsLooped,
					"ReverseTraverseWaypoints" => EnemyMovement.WaypointsReversed,
					"ReverseTraverseWaypointsLooped" => EnemyMovement.WaypointsReversedLooped,
					"ReturnToOrigin" or "ReturnToOriginWithoutFacing" => EnemyMovement.ReturnToOrigin,
					"Wander" => EnemyMovement.Wander,
					"LaunchFromDamage" => EnemyMovement.Launched,
					_ => EnemyMovement.None
				}
			};

			// A blow flings an enemy as hard as the kind of blow says; the least of them is the plain hit.
			if ( state.Movement == EnemyMovement.Launched )
			{
				(state.LaunchSpeed, state.LaunchAngle) = (1000 * Scale, 50);
				float least = float.MaxValue;
				if ( read.Get( "DamageTypeLaunchParamsOverrides" ) is Dictionary<object, object> launches )
					foreach ( var value in launches.Values )
						if ( value is UnrealProperties launch && launch.Float( "Magnitude" ) is > 0 and var magnitude && magnitude < least )
							(least, state.LaunchSpeed, state.LaunchAngle) = (magnitude, magnitude * Scale, launch.Float( "AngleDegrees", 45 ));
			}
			if ( read.Struct( "ExitStateEmitter" )?.Object( "EmitterTemplate" ).Path is { } leaving ) state.ExitEffect = ResourceUri( leaving, "prefab" );

			var windows = new Dictionary<int, (float From, float Until)>();
			UnrealMontage montage = null;
			try
			{
				if ( Content.Find( read.Object( "Montage" ).Path ?? "" ) is { } found ) montage = UnrealMontage.Read( found );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{title} {stateName}: {e.Message}" );
			}
			if ( montage is not null && montage.Segments.Count > 0 && sequences.TryGetValue( montage.Segments[0].Sequence, out string sequence ) )
			{
				state.Sequence = sequence;
				state.Rate = montage.Segments[0].Rate <= 0 ? 1 : montage.Segments[0].Rate;
				state.Length = montage.Length;
				state.Loops = montage.Loops;
				foreach ( var notify in montage.Notifies )
				{
					switch ( notify.Class )
					{
						case "AnimNotify_AkEvent_C":
							if ( SoundEventUri( notify.Properties.Object( "Event" ).Path ) is { } sound ) state.Cues.Add( new EnemyCue { Time = notify.Time, Sound = sound } );
							break;
						case "AnimNotify_PlayParticleEffect":
							if ( notify.Properties.Object( "PSTemplate" ).Path is { } effect ) state.Cues.Add( new EnemyCue { Time = notify.Time, Effect = ResourceUri( effect, "prefab" ), Offset = Beside( notify.Properties.Vector( "LocationOffset" ) ) } );
							break;
						case "FalconNotifyState_SpawnCollisionRegionFromStateMachine":
							if ( int.TryParse( notify.Name[(notify.Name.LastIndexOf( ' ' ) + 1)..], out int region ) ) windows[region] = (notify.Time, notify.Time + notify.Duration);
							break;
					}
				}
			}

			// What the state lets off as it is entered.
			if ( read.Struct( "EnterStateEmitter" ) is { } entry && entry.Object( "EmitterTemplate" ).Path is { } burst )
				state.Cues.Insert( 0, new EnemyCue { Effect = ResourceUri( burst, "prefab" ), Offset = Local( entry.Vector( "Location" ) ) } );

			var regions = read.Array( "CollisionRegionSettings" );
			for ( int i = 0; i < regions.Length; i++ )
			{
				if ( regions[i] is not UnrealProperties region ) continue;
				// A region hangs from the body, and is laid out in the body's terms: its length runs the way the body faces.
				var size3 = ToEngine( (Vector3)System.Numerics.Vector3.Transform( region.Vector( "Dimensions" ) * bodySize, bodyTurn ) ) * size;
				var made = new EnemyRegion
				{
					Center = Beside( region.Struct( "Transform" )?.Vector( "Translation" ) ?? default ),
					Extents = new Vector3( MathF.Abs( size3.x ), MathF.Abs( size3.y ), MathF.Abs( size3.z ) ),
					Damage = MathF.Max( region.Float( "CollisionMagnitude", 1 ), 1 ) * HitDamage
				};
				if ( windows.TryGetValue( i, out var window ) ) (made.From, made.Until) = window;
				state.Regions.Add( made );
			}
			enemy.States.Add( state );
		}
		return enemy.States.Count == 0 ? null : enemy;
	}

	/// <summary>
	/// The plainest of the animations named for something: the shortest name, and the first of those.
	/// </summary>
	static string Plainest( IEnumerable<string> names, string word ) =>
		names.Where( n => n.Contains( word, StringComparison.OrdinalIgnoreCase ) ).OrderBy( n => n.Length ).ThenBy( n => n, StringComparer.Ordinal ).FirstOrDefault();

	List<EnemyTrigger> Triggers( object[] read )
	{
		var triggers = new List<EnemyTrigger>();
		foreach ( var item in read )
		{
			if ( item is not UnrealProperties trigger ) continue;
			var made = new EnemyTrigger
			{
				Kinds = trigger.Int( "TriggerType" ),
				All = trigger.Bool( "bLogicalAndTrigger" ),
				Next = trigger.String( "NextStateName" ),
				Time = trigger.Float( "Time" ),
				Distance = trigger.Float( "Distance" ) * Scale
			};
			if ( trigger.Bool( "bChooseRandomNextState" ) && trigger.Get( "RandomNextState" ) is Dictionary<object, object> among )
				foreach ( var name in among.Keys ) made.Among.Add( name.ToString() );
			triggers.Add( made );
		}
		return triggers;
	}
}
